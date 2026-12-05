// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="GuestCircuitHandler"/> and <see cref="SessionRevalidatingAuthenticationStateProvider"/>.</summary>
[DebuggerDisplay("GuestCircuitHandlerTests")]
public sealed class GuestCircuitHandlerTests : IDisposable
{
    /// <summary>Invite used by the tests.</summary>
    private const string InviteId = "inv-1";

    /// <summary>Collaborator name.</summary>
    private const string GuestName = "alice";

    /// <summary>Milliseconds between session checks in the revalidation test.</summary>
    private const int CheckMilliseconds = 50;

    /// <summary>Most seconds to wait for the page to be signed out.</summary>
    private const int WaitSeconds = 10;

    /// <summary>Audit log.</summary>
    private readonly SecurityAuditLog _auditLog = new(TimeProvider.System);

    /// <summary>Recorded audit entries.</summary>
    private readonly List<AuditEntry> _entries = [];

    /// <summary>Initializes a new instance of the <see cref="GuestCircuitHandlerTests"/> class.</summary>
    public GuestCircuitHandlerTests() => _ = _auditLog.Entries.Subscribe(_entries.Add);

    /// <summary>Gets a signed-in collaborator.</summary>
    private static AuthenticationState GuestState =>
        new(RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, GuestName, InviteId, "hash")));

    /// <summary>Gets a signed-out user.</summary>
    private static AuthenticationState SignedOut => new(new());

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _auditLog.Dispose();

    /// <summary>Verifies the owner takes no slot, collaborators are capped per invite with an audit entry, and closing frees the slot once.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OnCircuitOpened_CapsPagesPerInvite(CancellationToken cancellationToken)
    {
        var limiter = new GuestCircuitLimiter();
        var auth = new TestAuthenticationStateProvider(GuestState);
        var handlers = new List<GuestCircuitHandler>();
        for (var i = 0; i < GuestCircuitLimiter.Limit; i++)
        {
            var handler = new GuestCircuitHandler(limiter, auth, _auditLog);
            await handler.OnCircuitOpenedAsync(null!, cancellationToken);
            handlers.Add(handler);
        }

        using var extra = new GuestCircuitHandler(limiter, auth, _auditLog);
        await Assert.That(async () => await extra.OnCircuitOpenedAsync(null!, cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(_entries[^1].Actor).IsEqualTo($"invite:{InviteId} ({GuestName})");

        await handlers[0].OnCircuitClosedAsync(null!, cancellationToken);
        handlers[0].Dispose();
        handlers[0].Dispose();
        await Assert.That(limiter.TryEnter(InviteId)).IsTrue();
        await Assert.That(limiter.TryEnter(InviteId)).IsFalse();

        using var owner = new GuestCircuitHandler(limiter, new TestAuthenticationStateProvider(new(RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner))), _auditLog);
        await owner.OnCircuitOpenedAsync(null!, cancellationToken);
        foreach (var handler in handlers)
        {
            handler.Dispose();
        }
    }

    /// <summary>Verifies a page that is signed out frees its slot, a page still signed in keeps it, and a cancelled check is ignored.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AuthenticationStateChanged_SignedOut_FreesSlot(CancellationToken cancellationToken)
    {
        var limiter = new GuestCircuitLimiter();
        var auth = new TestAuthenticationStateProvider(GuestState);
        using var handler = new GuestCircuitHandler(limiter, auth, _auditLog);
        await handler.OnCircuitOpenedAsync(null!, cancellationToken);
        for (var i = 1; i < GuestCircuitLimiter.Limit; i++)
        {
            _ = limiter.TryEnter(InviteId);
        }

        auth.Raise(Task.FromResult(GuestState));
        auth.Raise(Task.FromCanceled<AuthenticationState>(new(canceled: true)));
        await Assert.That(limiter.TryEnter(InviteId)).IsFalse();

        auth.Raise(Task.FromResult(SignedOut));
        await Assert.That(limiter.TryEnter(InviteId)).IsTrue();
    }

    /// <summary>Verifies the owner always stays signed in and a collaborator only while their session is live.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SessionRevalidation_ChecksLiveSession()
    {
        using var gate = new InviteGate(TimeProvider.System);
        var (_, secret) = gate.MintInvite(GuestName, lifetime: null);
        _ = gate.TryRedeemInvite(secret, out var sessionToken, out _);
        _ = gate.TryValidateSession(sessionToken, out var session);
        var live = new AuthenticationState(RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, GuestName, session!.InviteId, session.SessionHash)));
        using var provider = new SessionRevalidatingAuthenticationStateProvider(NullLoggerFactory.Instance, gate);
        provider.SetAuthenticationState(Task.FromResult(live));

        await Assert.That(provider.IsStillSignedIn(new(RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner)), CancellationToken.None)).IsTrue();
        await Assert.That(provider.IsStillSignedIn(live, CancellationToken.None)).IsTrue();
        await Assert.That(provider.IsStillSignedIn(GuestState, CancellationToken.None)).IsFalse();
        await Assert.That(() => provider.IsStillSignedIn(live, new(canceled: true))).Throws<OperationCanceledException>();

        _ = gate.EndSession(sessionToken);
        await Assert.That(provider.IsStillSignedIn(live, CancellationToken.None)).IsFalse();
    }

    /// <summary>Verifies the audit entry for a refused page still names the invite when the collaborator has no name.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OnCircuitOpened_UnnamedGuestOverLimit_AuditsInvite(CancellationToken cancellationToken)
    {
        var limiter = new GuestCircuitLimiter();
        for (var i = 0; i < GuestCircuitLimiter.Limit; i++)
        {
            _ = limiter.TryEnter(InviteId);
        }

        var unnamed = new AuthenticationState(new(new ClaimsIdentity([new Claim(RequestAccessHelpers.InviteIdClaimType, InviteId)], "test")));
        using var handler = new GuestCircuitHandler(limiter, new TestAuthenticationStateProvider(unnamed), _auditLog);

        await Assert.That(async () => await handler.OnCircuitOpenedAsync(null!, cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(_entries[^1].Actor).IsEqualTo($"invite:{InviteId} ()");
    }

    /// <summary>Verifies the periodic check signs out a page whose session has ended, and a user with no claims is never kept signed in.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SessionRevalidation_EndedSession_SignsPageOut(CancellationToken cancellationToken)
    {
        using var gate = new InviteGate(TimeProvider.System);
        using var provider = new SessionRevalidatingAuthenticationStateProvider(NullLoggerFactory.Instance, gate, TimeSpan.FromMilliseconds(CheckMilliseconds));
        var signedOut = new TaskCompletionSource<AuthenticationState>(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.AuthenticationStateChanged += task => _ = CompleteWhenSignedOutAsync(task, signedOut);

        provider.SetAuthenticationState(Task.FromResult(GuestState));
        var result = await signedOut.Task.WaitAsync(TimeSpan.FromSeconds(WaitSeconds), cancellationToken);

        await Assert.That(result.User.Identity!.IsAuthenticated).IsFalse();
        await Assert.That(provider.IsStillSignedIn(SignedOut, CancellationToken.None)).IsFalse();
    }

    /// <summary>Completes <paramref name="signedOut"/> once <paramref name="task"/> gives a signed-out state.</summary>
    /// <param name="task">New authentication state.</param>
    /// <param name="signedOut">Completion to set.</param>
    /// <returns>A task that completes when the state is known.</returns>
    private static async Task CompleteWhenSignedOutAsync(Task<AuthenticationState> task, TaskCompletionSource<AuthenticationState> signedOut)
    {
        var state = await task;
        if (state.User.Identity is not { IsAuthenticated: true })
        {
            _ = signedOut.TrySetResult(state);
        }
    }

    /// <summary>Authentication state provider whose state and change events the test controls.</summary>
    /// <param name="state">State to report.</param>
    [DebuggerDisplay("TestAuthenticationStateProvider")]
    private sealed class TestAuthenticationStateProvider(AuthenticationState state) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);

        /// <summary>Raises a change.</summary>
        /// <param name="next">New state task.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Raise(Task<AuthenticationState> next) => NotifyAuthenticationStateChanged(next);
    }
}
