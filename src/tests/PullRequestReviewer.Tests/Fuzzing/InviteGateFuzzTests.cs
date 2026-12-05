// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that mint, redeem, sign out, revoke and reload invites against a model of who should get in.</summary>
[DebuggerDisplay("InviteGateFuzzTests")]
public sealed class InviteGateFuzzTests
{
    /// <summary>Sequences tried.</summary>
    private const long Sequences = 400;

    /// <summary>Most steps in one sequence, enough to pass the per-invite session limit.</summary>
    private const int MaxSteps = 40;

    /// <summary>Most browser sessions one invite may keep.</summary>
    private const int MaxSessionsPerInvite = 10;

    /// <summary>Longest label kept.</summary>
    private const int MaxLabelChars = 60;

    /// <summary>Largest pick value, used to choose tokens, sessions and lifetimes.</summary>
    private const int MaxPick = 400;

    /// <summary>Weight of steps that redeem an invite, so sessions pile up.</summary>
    private const int RedeemWeight = 6;

    /// <summary>Weight of every other step.</summary>
    private const int OtherWeight = 2;

    /// <summary>Lifetimes to mint with, in hours: none, negative, short, the default and past the cap.</summary>
    private static readonly int?[] LifetimeHours = [null, -5, 0, 1, 24, 168, 720, 721, 100_000];

    /// <summary>When the clock starts.</summary>
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>What one step of a sequence does.</summary>
    private enum StepKind
    {
        /// <summary>Mint an invite.</summary>
        Mint = 0,

        /// <summary>Redeem a minted invite.</summary>
        Redeem = 1,

        /// <summary>Redeem a made-up token.</summary>
        RedeemText = 2,

        /// <summary>Check a session.</summary>
        Validate = 3,

        /// <summary>Sign a session out.</summary>
        EndSession = 4,

        /// <summary>Revoke one invite.</summary>
        Revoke = 5,

        /// <summary>Revoke every invite.</summary>
        RevokeAll = 6,

        /// <summary>Move the clock forward.</summary>
        Advance = 7,

        /// <summary>Restart from the saved file.</summary>
        Reload = 8,

        /// <summary>Overwrite the saved file with any text, then restart.</summary>
        Corrupt = 9,
    }

    /// <summary>Verifies any sequence lets in exactly the live invites, keeps sessions tied to live invites, and survives a restart and a damaged file.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InviteGate_AnySequence_LetsInOnlyLiveInvites()
    {
        var kind = Gen.Frequency(
            (RedeemWeight, Gen.Const(StepKind.Redeem)),
            (OtherWeight, Gen.Enum<StepKind>()));
        var steps = Gen.Select(kind, Gen.Int[0, MaxPick], FuzzInputs.Text, static (k, pick, text) => new Step(k, pick, text)).Array[1, MaxSteps];
        await Assert.That(() => steps.Sample(RunSequence, iter: Sequences)).ThrowsNothing();
    }

    /// <summary>Runs one sequence and checks the gate against the model after every step.</summary>
    /// <param name="sequence">Steps to run.</param>
    /// <exception cref="InvalidDataException">Thrown when a disposed gate still mints invites.</exception>
    private static void RunSequence(Step[] sequence)
    {
        var path = Path.Combine(Path.GetTempPath(), $"prr-invite-fuzz-{Guid.NewGuid():N}.json");
        var model = new Model(new(Start), path);
        try
        {
            foreach (var step in sequence)
            {
                Apply(model, step);
                Check(model);
            }

            model.Gate.Dispose();
            if (!Throws<ObjectDisposedException>(() => model.Gate.MintInvite("after", lifetime: null)))
            {
                throw new InvalidDataException("A disposed gate minted an invite");
            }
        }
        finally
        {
            model.Gate.Dispose();
            File.Delete(path);
        }
    }

    /// <summary>Applies one step to the gate and the model.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step to apply.</param>
    /// <exception cref="InvalidDataException">Thrown when the gate disagrees with the model.</exception>
    private static void Apply(Model model, Step step)
    {
        switch (step.Kind)
        {
            case StepKind.Mint:
            {
                Mint(model, step);
                break;
            }

            case StepKind.Redeem or StepKind.RedeemText:
            {
                Redeem(model, step);
                break;
            }

            case StepKind.Validate:
            {
                _ = model.Gate.TryValidateSession(Pick(model.Sessions, step)?.Token ?? step.Text, out _);
                break;
            }

            case StepKind.EndSession:
            {
                EndSession(model, step);
                break;
            }

            case StepKind.Revoke:
            {
                Revoke(model, step);
                break;
            }

            case StepKind.RevokeAll:
            {
                model.Gate.RevokeAll();
                model.Invites.ForEach(static i => i.Revoked = true);
                break;
            }

            case StepKind.Advance:
            {
                model.Clock.Advance(TimeSpan.FromHours(step.Pick));
                break;
            }

            default:
            {
                Restart(model, step);
                break;
            }
        }
    }

    /// <summary>Mints an invite and checks its label and expiry.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step with the label and lifetime.</param>
    /// <exception cref="InvalidDataException">Thrown when the invite breaks a rule.</exception>
    private static void Mint(Model model, Step step)
    {
        var hours = LifetimeHours[step.Pick % LifetimeHours.Length];
        var (record, token) = model.Gate.MintInvite(step.Text, hours is { } h ? TimeSpan.FromHours(h) : null);
        var now = model.Clock.GetUtcNow();
        if (record.Label.Length is 0 or > MaxLabelChars || HasControlCharacter(record.Label) || record.ExpiresAt <= now || record.ExpiresAt > now + InviteGate.MaximumInviteLifetime)
        {
            throw new InvalidDataException($"Bad invite: {record}");
        }

        model.Invites.Add(new(record.Id, token, record.ExpiresAt));
    }

    /// <summary>Redeems a minted invite or made-up text and checks the result against the model.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step with the pick or text.</param>
    /// <exception cref="InvalidDataException">Thrown when the gate disagrees with the model.</exception>
    private static void Redeem(Model model, Step step)
    {
        var invite = step.Kind == StepKind.Redeem ? Pick(model.Invites, step) : null;
        var token = invite?.Token ?? step.Text;
        var redeemed = model.Gate.TryRedeemInvite(token, out var session, out _);
        var expected = invite is not null && invite.IsLive(model.Clock.GetUtcNow());
        if (redeemed != expected && (invite is not null || redeemed))
        {
            throw new InvalidDataException($"Redeeming {(invite is null ? "text" : invite.Id)} gave {redeemed}, expected {expected}");
        }

        if (redeemed)
        {
            model.Sessions.Add(new(session!, invite!));
        }
    }

    /// <summary>Signs a session out and checks it stops working.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step with the pick.</param>
    /// <exception cref="InvalidDataException">Thrown when the session still works.</exception>
    private static void EndSession(Model model, Step step)
    {
        var session = Pick(model.Sessions, step);
        _ = model.Gate.EndSession(session?.Token ?? step.Text);
        if (session is null)
        {
            return;
        }

        session.Ended = true;
        if (model.Gate.TryValidateSession(session.Token, out _))
        {
            throw new InvalidDataException("A signed-out session still works");
        }
    }

    /// <summary>Revokes a minted invite or made-up id.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step with the pick or text.</param>
    private static void Revoke(Model model, Step step)
    {
        var invite = Pick(model.Invites, step);
        try
        {
            _ = model.Gate.RevokeInvite(invite?.Id ?? step.Text);
        }
        catch (ArgumentException)
        {
            // A blank id is refused, which is the expected outcome.
        }

        invite?.Revoked = true;
    }

    /// <summary>Restarts the gate from its saved file, first damaging the file for a corrupt step.</summary>
    /// <param name="model">Gate and model.</param>
    /// <param name="step">Step with the replacement text.</param>
    private static void Restart(Model model, Step step)
    {
        model.Gate.Dispose();
        if (step.Kind == StepKind.Corrupt)
        {
            File.WriteAllText(model.Path, step.Text);
            model.Invites.ForEach(static i => i.Revoked = true);
        }

        model.Gate = new(model.Clock, model.Path);
    }

    /// <summary>Checks the safety rules: only live sessions of live invites work, and no invite keeps too many.</summary>
    /// <param name="model">Gate and model.</param>
    /// <exception cref="InvalidDataException">Thrown when a rule does not hold.</exception>
    private static void Check(Model model)
    {
        var now = model.Clock.GetUtcNow();
        var perInvite = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var session in model.Sessions)
        {
            var valid = model.Gate.TryValidateSession(session.Token, out var guest);
            if (!valid)
            {
                continue;
            }

            if (session.Ended || !session.Invite.IsLive(now) || guest!.InviteId != session.Invite.Id || !model.Gate.IsSessionActive(guest.SessionHash))
            {
                throw new InvalidDataException($"Session of {session.Invite.Id} works after it should have stopped");
            }

            perInvite[guest.InviteId] = perInvite.GetValueOrDefault(guest.InviteId) + 1;
        }

        foreach (var (id, count) in perInvite)
        {
            if (count > MaxSessionsPerInvite)
            {
                throw new InvalidDataException($"Invite {id} keeps {count} sessions");
            }
        }
    }

    /// <summary>Checks whether text holds a control character, which could break a line in the audit log.</summary>
    /// <param name="text">Text to check.</param>
    /// <returns><see langword="true"/> when any character is a control character.</returns>
    private static bool HasControlCharacter(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsControl(ch))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Picks an item for a step, or nothing when the list is empty.</summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="items">Items to pick from.</param>
    /// <param name="step">Step with the pick.</param>
    /// <returns>The item, or <see langword="null"/>.</returns>
    private static T? Pick<T>(List<T> items, Step step)
        where T : class =>
        items.Count == 0 ? null : items[step.Pick % items.Count];

    /// <summary>Checks whether <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
    /// <typeparam name="TException">Expected exception.</typeparam>
    /// <param name="action">Action to run.</param>
    /// <returns><see langword="true"/> when it threw.</returns>
    private static bool Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>A minted invite as the model sees it.</summary>
    /// <param name="id">Invite id.</param>
    /// <param name="token">Raw invite token.</param>
    /// <param name="expiresAt">When it expires.</param>
    [DebuggerDisplay("{Id} Revoked={Revoked}")]
    private sealed class ModelInvite(string id, string token, DateTimeOffset expiresAt)
    {
        /// <summary>Gets the invite id.</summary>
        public string Id { get; } = id;

        /// <summary>Gets the raw invite token.</summary>
        public string Token { get; } = token;

        /// <summary>Gets or sets a value indicating whether the invite was revoked or lost.</summary>
        public bool Revoked { get; set; }

        /// <summary>Checks whether the invite still lets people in.</summary>
        /// <param name="now">Current time.</param>
        /// <returns><see langword="true"/> while it is unrevoked and unexpired.</returns>
        public bool IsLive(DateTimeOffset now) => !Revoked && now < expiresAt;
    }

    /// <summary>A redeemed browser session as the model sees it.</summary>
    /// <param name="token">Raw session token.</param>
    /// <param name="invite">Invite it was redeemed from.</param>
    [DebuggerDisplay("{Invite.Id} Ended={Ended}")]
    private sealed class ModelSession(string token, ModelInvite invite)
    {
        /// <summary>Gets the raw session token.</summary>
        public string Token { get; } = token;

        /// <summary>Gets the invite the session was redeemed from.</summary>
        public ModelInvite Invite { get; } = invite;

        /// <summary>Gets or sets a value indicating whether the session was signed out.</summary>
        public bool Ended { get; set; }
    }

    /// <summary>The gate under test and what the model expects of it.</summary>
    [DebuggerDisplay("Invites = {Invites.Count}")]
    private sealed class Model
    {
        /// <summary>Initializes a new instance of the <see cref="Model"/> class.</summary>
        /// <param name="clock">Clock the gate reads.</param>
        /// <param name="path">File the gate saves to.</param>
        public Model(ManualTimeProvider clock, string path)
        {
            Clock = clock;
            Path = path;
            Gate = new(clock, path);
        }

        /// <summary>Gets the clock the gate reads.</summary>
        public ManualTimeProvider Clock { get; }

        /// <summary>Gets the file the gate saves to.</summary>
        public string Path { get; }

        /// <summary>Gets or sets the gate under test.</summary>
        public InviteGate Gate { get; set; }

        /// <summary>Gets the invites minted so far.</summary>
        public List<ModelInvite> Invites { get; } = [];

        /// <summary>Gets the sessions redeemed so far.</summary>
        public List<ModelSession> Sessions { get; } = [];
    }

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Pick">Which invite, session or lifetime.</param>
    /// <param name="Text">Label, made-up token or file text.</param>
    [DebuggerDisplay("{Kind} {Pick}")]
    private sealed record Step(StepKind Kind, int Pick, string Text);
}
