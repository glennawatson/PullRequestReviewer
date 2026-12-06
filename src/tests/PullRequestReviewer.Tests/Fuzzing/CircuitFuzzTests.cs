// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Claims;
using CsCheck;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for what guards a live page: the per-invite page limit, the session re-check and the audit log feed.</summary>
[DebuggerDisplay("CircuitFuzzTests")]
public sealed class CircuitFuzzTests
{
    /// <summary>Most characters the audit log keeps of one field.</summary>
    private const int AuditFieldChars = 300;

    /// <summary>One audit field in this many is longer than the log keeps.</summary>
    private const int LongTextOdds = 3;

    /// <summary>Character long audit fields are made of.</summary>
    private const char LongTextFiller = (char)0x61;

    /// <summary>Name the collaborator signs in with.</summary>
    private const string GuestName = "alice";

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 60;

    /// <summary>Most page handlers alive at once in a sequence.</summary>
    private const int MaxHandlers = 24;

    /// <summary>Weight of opening a page against the other steps.</summary>
    private const int OpenWeight = 4;

    /// <summary>How often the session re-check runs in the timed check.</summary>
    private static readonly TimeSpan QuickCheck = TimeSpan.FromMilliseconds(20);

    /// <summary>Longest wait for the session re-check to sign a page out.</summary>
    private static readonly TimeSpan SignOutWait = TimeSpan.FromSeconds(10);

    /// <summary>Invites a page can be opened for.</summary>
    private static readonly string[] InviteIds = ["inv-alice", "inv-bob"];

    /// <summary>Audit outcomes, plus one the app never writes.</summary>
    private static readonly string[] Outcomes = [AuditOutcomes.Success, AuditOutcomes.Denied, AuditOutcomes.Info, "other"];

    /// <summary>What one step does to the pages.</summary>
    private enum StepKind
    {
        /// <summary>Open a page as someone.</summary>
        Open = 0,

        /// <summary>Close a page.</summary>
        Close = 1,

        /// <summary>Dispose a page's handler.</summary>
        Dispose = 2,

        /// <summary>Sign a page out.</summary>
        SignOut = 3,

        /// <summary>Tell a page it is still signed in.</summary>
        StaySignedIn = 4,

        /// <summary>The page's sign-in check is cut short as the page closes.</summary>
        Interrupted = 5,

        /// <summary>A slot is given back for an invite that holds none.</summary>
        StrayExit = 6,
    }

    /// <summary>Who opens a page.</summary>
    private enum Who
    {
        /// <summary>The owner, who has no page limit.</summary>
        Owner = 0,

        /// <summary>A collaborator on the first invite.</summary>
        Alice = 1,

        /// <summary>A collaborator on the second invite.</summary>
        Bob = 2,

        /// <summary>Nobody signed in.</summary>
        Nobody = 3,
    }

    /// <summary>Users the session re-check sees.</summary>
    private enum UserKind
    {
        /// <summary>The owner.</summary>
        Owner = 0,

        /// <summary>A collaborator with a live session.</summary>
        LiveGuest = 1,

        /// <summary>A collaborator claiming a made-up session.</summary>
        MadeUpSession = 2,

        /// <summary>Someone with a made-up role.</summary>
        AnyRole = 3,

        /// <summary>Nobody signed in.</summary>
        Nobody = 4,
    }

    /// <summary>Verifies any sequence of page opens, closes and sign-outs keeps each invite within its page limit, and frees every slot at the end.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CircuitHandlers_AnySequence_KeepEachInviteWithinLimit(CancellationToken cancellationToken)
    {
        var step = Gen.Frequency(
            (OpenWeight, Gen.Select(Gen.Enum<Who>(), static who => new Step(StepKind.Open, who, 0))),
            (1, Gen.Select(Gen.Enum<StepKind>(), Gen.Int[0, MaxHandlers], static (kind, pick) => new Step(kind, Who.Nobody, pick))));
        await step.Array[1, MaxSteps].SampleAsync(async sequence => await RunSequenceAsync(sequence, cancellationToken), threads: 1);
    }

    /// <summary>Verifies the session re-check keeps exactly the owner and collaborators whose session is still live.</summary>
    [Test]
    public void IsStillSignedIn_AnyUser_KeepsOnlyOwnerAndLiveSessions()
    {
        var principal = Gen.Select(Gen.Enum<UserKind>(), FuzzInputs.OptionalText, static (kind, text) => (kind, text));
        principal.Array[1, 6].Sample(static users =>
        {
            using var gate = new InviteGate();
            using var provider = new SessionRevalidatingAuthenticationStateProvider(NullLoggerFactory.Instance, gate);
            var (_, secret) = gate.MintInvite(GuestName, lifetime: null);
            _ = gate.TryRedeemInvite(secret, out var sessionToken, out _);
            _ = gate.TryValidateSession(sessionToken, out var live);
            foreach (var (kind, text) in users)
            {
                var (user, expected) = BuildUser(kind, text, live!.SessionHash);
                if (provider.IsStillSignedIn(new(user), CancellationToken.None) != expected)
                {
                    return false;
                }
            }

            return true;
        });
    }

    /// <summary>Verifies a page whose session ended is signed out by the timed re-check.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    /// <exception cref="InvalidDataException">Thrown when a page whose session ended stays signed in.</exception>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public async Task Revalidation_EndedSession_SignsPageOut(CancellationToken cancellationToken)
    {
        // An ended session is always tried once, since only it waits for the timed re-check.
        if (!await CheckRevalidationAsync(endSession: true, cancellationToken))
        {
            throw new InvalidDataException("A page whose session ended stayed signed in");
        }

        await Gen.Bool.SampleAsync(
            async endSession => await CheckRevalidationAsync(endSession, cancellationToken),
            iter: OpenWeight,
            threads: 1);
    }

    /// <summary>Verifies every audit entry is written to the log once, as a warning exactly when it was denied.</summary>
    [Test]
    public void AuditLogForwarder_AnyEntries_LogsEachOnceAtTheRightLevel()
    {
        var name = Gen.Frequency(
            (LongTextOdds, FuzzInputs.Text.Where(static t => !string.IsNullOrWhiteSpace(t))),
            (1, Gen.Int[AuditFieldChars + 1, AuditFieldChars * LongTextOdds].Select(static n => new string(LongTextFiller, n))));
        var entry = Gen.Select(name, name, Gen.OneOf(Outcomes), name, FuzzInputs.OptionalText, FuzzInputs.OptionalText, FuzzInputs.OptionalText);
        entry.Array[0, 8].Sample(static entries =>
        {
            using var auditLog = new SecurityAuditLog(TimeProvider.System);
            var logger = new CountingLogger();
            using (AuditLogForwarder.Attach(auditLog, logger))
            {
                foreach (var (category, action, outcome, actor, source, target, detail) in entries)
                {
                    _ = auditLog.Record(category, action, outcome, actor, source, target, detail);
                }
            }

            var denied = 0;
            foreach (var item in entries)
            {
                denied += item.Item3 == AuditOutcomes.Denied ? 1 : 0;
            }

            return logger.Warnings == denied && logger.Informations == entries.Length - denied;
        });
    }

    /// <summary>Signs a page in on a live session, ends the session or not, and checks the timed re-check agrees.</summary>
    /// <param name="endSession">Whether the session ends.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the page is signed out exactly when the session ended.</returns>
    private static async Task<bool> CheckRevalidationAsync(bool endSession, CancellationToken cancellationToken)
    {
        using var gate = new InviteGate();
        using var provider = new SessionRevalidatingAuthenticationStateProvider(NullLoggerFactory.Instance, gate, QuickCheck);
        var (_, secret) = gate.MintInvite(GuestName, lifetime: null);
        _ = gate.TryRedeemInvite(secret, out var sessionToken, out _);
        _ = gate.TryValidateSession(sessionToken, out var guest);
        provider.SetAuthenticationState(Task.FromResult(new AuthenticationState(
            RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, GuestName, guest!.InviteId, guest.SessionHash)))));

        // Setting the state raises its own change, so only changes after it count.
        var signedOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.AuthenticationStateChanged += _ => signedOut.TrySetResult();
        if (endSession)
        {
            _ = gate.EndSession(sessionToken);
            await signedOut.Task.WaitAsync(SignOutWait, cancellationToken);
            var state = await provider.GetAuthenticationStateAsync();
            return state.User.Identity?.IsAuthenticated != true;
        }

        return !signedOut.Task.IsCompleted;
    }

    /// <summary>Runs one sequence of page events and checks the limit after each.</summary>
    /// <param name="sequence">Steps.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when a page opens past the limit, is refused below it, or a slot is never freed.</exception>
    private static async Task RunSequenceAsync(Step[] sequence, CancellationToken cancellationToken)
    {
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        var limiter = new GuestCircuitLimiter();
        var pages = new List<Page>();
        var held = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var step in sequence)
        {
            if (step.Kind == StepKind.Open)
            {
                await OpenAsync(step.Who, limiter, auditLog, pages, held, cancellationToken);
                continue;
            }

            if (step.Kind == StepKind.StrayExit)
            {
                limiter.Exit($"inv-unknown-{step.Pick}");
                continue;
            }

            if (pages.Count == 0)
            {
                continue;
            }

            var page = pages[step.Pick % pages.Count];
            await ApplyAsync(step.Kind, page, held, cancellationToken);
        }

        foreach (var page in pages)
        {
            page.Handler.Dispose();
        }

        foreach (var invite in InviteIds)
        {
            for (var i = 0; i < GuestCircuitLimiter.Limit; i++)
            {
                if (!limiter.TryEnter(invite))
                {
                    throw new InvalidDataException($"Slot {i} for {invite} was never freed after {string.Join(", ", sequence)}");
                }
            }
        }
    }

    /// <summary>Opens a page and checks it was let in exactly when the invite had a free slot.</summary>
    /// <param name="who">Who opens it.</param>
    /// <param name="limiter">Page limiter.</param>
    /// <param name="auditLog">Audit log.</param>
    /// <param name="pages">Pages opened so far.</param>
    /// <param name="held">Slots each invite holds, by the model.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the page has opened or been refused.</returns>
    /// <exception cref="InvalidDataException">Thrown when the limiter disagrees with the model.</exception>
    private static async Task OpenAsync(
        Who who,
        GuestCircuitLimiter limiter,
        SecurityAuditLog auditLog,
        List<Page> pages,
        Dictionary<string, int> held,
        CancellationToken cancellationToken)
    {
        var invite = who switch
        {
            Who.Alice => InviteIds[0],
            Who.Bob => InviteIds[1],
            _ => null,
        };
        var auth = new SwitchableAuthenticationStateProvider(StateFor(who, invite));
        var handler = new GuestCircuitHandler(limiter, auth, auditLog);
        var expectOpen = invite is null || held.GetValueOrDefault(invite) < GuestCircuitLimiter.Limit;
        try
        {
            await handler.OnCircuitOpenedAsync(null!, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            handler.Dispose();
            if (expectOpen)
            {
                throw new InvalidDataException($"A page for {who} was refused below the limit.");
            }

            return;
        }

        if (!expectOpen)
        {
            throw new InvalidDataException($"A page for {who} opened past the limit.");
        }

        if (invite is not null)
        {
            held[invite] = held.GetValueOrDefault(invite) + 1;
        }

        pages.Add(new(handler, auth, invite));
    }

    /// <summary>Applies a close, dispose or sign-in change to an open page and updates the model.</summary>
    /// <param name="kind">What happens.</param>
    /// <param name="page">Page.</param>
    /// <param name="held">Slots each invite holds, by the model.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the change has been handled.</returns>
    private static async Task ApplyAsync(StepKind kind, Page page, Dictionary<string, int> held, CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case StepKind.Close:
            {
                await page.Handler.OnCircuitClosedAsync(null!, cancellationToken);
                Release(page, held);
                break;
            }

            case StepKind.Dispose:
            {
                page.Handler.Dispose();
                Release(page, held);
                break;
            }

            case StepKind.SignOut:
            {
                page.Auth.Raise(Task.FromResult(new AuthenticationState(new ClaimsPrincipal())));
                Release(page, held);
                break;
            }

            case StepKind.Interrupted:
            {
                // An interrupted check says nothing about the session, so the page keeps its slot until it closes.
                page.Auth.Raise(Task.FromCanceled<AuthenticationState>(new(canceled: true)));
                break;
            }

            default:
            {
                page.Auth.Raise(page.Auth.GetAuthenticationStateAsync());
                break;
            }
        }
    }

    /// <summary>Marks a page's slot as freed in the model; a page frees its slot at most once.</summary>
    /// <param name="page">Page.</param>
    /// <param name="held">Slots each invite holds, by the model.</param>
    private static void Release(Page page, Dictionary<string, int> held)
    {
        if (page.Invite is null || page.Released)
        {
            return;
        }

        page.Released = true;
        held[page.Invite]--;
    }

    /// <summary>Builds the sign-in state for someone.</summary>
    /// <param name="who">Who.</param>
    /// <param name="invite">Their invite, if any.</param>
    /// <returns>The state.</returns>
    private static AuthenticationState StateFor(Who who, string? invite) => who switch
    {
        Who.Owner => new(RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner)),
        Who.Nobody => new(new ClaimsPrincipal()),
        _ => new(RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, who.ToString(), invite, $"hash-{invite}"))),
    };

    /// <summary>Builds a user for the session re-check and says whether it should stay signed in.</summary>
    /// <param name="kind">Which kind of user.</param>
    /// <param name="text">Text for names and hashes.</param>
    /// <param name="liveHash">Hash of a live session.</param>
    /// <returns>The user, and whether it should stay signed in.</returns>
    private static (ClaimsPrincipal User, bool Expected) BuildUser(UserKind kind, string? text, string liveHash) => kind switch
    {
        UserKind.Owner => (RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner), true),
        UserKind.LiveGuest => (RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, GuestName, "inv", liveHash)), true),

        // Generated text is never a real session hash, which is a long random value.
        UserKind.MadeUpSession => (RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, GuestName, "inv", text)), false),
        UserKind.AnyRole => (new ClaimsPrincipal(new ClaimsIdentity([new Claim(RequestAccessHelpers.RoleClaimType, text ?? string.Empty)], "test")), false),
        _ => (new ClaimsPrincipal(), false),
    };

    /// <summary>An open page.</summary>
    /// <param name="handler">Its circuit handler.</param>
    /// <param name="auth">Its sign-in state.</param>
    /// <param name="invite">Its invite, or <see langword="null"/> for the owner and signed-out callers.</param>
    [DebuggerDisplay("Page {Invite}")]
    private sealed class Page(GuestCircuitHandler handler, SwitchableAuthenticationStateProvider auth, string? invite)
    {
        /// <summary>Gets the circuit handler.</summary>
        public GuestCircuitHandler Handler { get; } = handler;

        /// <summary>Gets the sign-in state.</summary>
        public SwitchableAuthenticationStateProvider Auth { get; } = auth;

        /// <summary>Gets the invite.</summary>
        public string? Invite { get; } = invite;

        /// <summary>Gets or sets a value indicating whether the page has freed its slot.</summary>
        public bool Released { get; set; }
    }

    /// <summary>Sign-in state that a test can change.</summary>
    /// <param name="state">Starting state.</param>
    [DebuggerDisplay("SwitchableAuthenticationStateProvider")]
    private sealed class SwitchableAuthenticationStateProvider(AuthenticationState state) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);

        /// <summary>Raises a sign-in state change.</summary>
        /// <param name="next">New state.</param>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void Raise(Task<AuthenticationState> next) => NotifyAuthenticationStateChanged(next);
    }

    /// <summary>Logger that counts entries by level.</summary>
    [DebuggerDisplay("Warnings = {Warnings}, Informations = {Informations}")]
    private sealed class CountingLogger : ILoggerFactory, ILogger
    {
        /// <summary>Gets how many warnings were written.</summary>
        public int Warnings { get; private set; }

        /// <summary>Gets how many information entries were written.</summary>
        public int Informations { get; private set; }

        /// <inheritdoc />
        public void AddProvider(ILoggerProvider provider)
        {
        }

        /// <inheritdoc />
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public ILogger CreateLogger(string categoryName) => this;

        /// <inheritdoc />
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings++;
            }
            else if (logLevel == LogLevel.Information)
            {
                Informations++;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What happens.</param>
    /// <param name="Who">Who opens a page.</param>
    /// <param name="Pick">Which open page the step affects.</param>
    [DebuggerDisplay("{Kind} {Who} {Pick}")]
    private sealed record Step(StepKind Kind, Who Who, int Pick);
}
