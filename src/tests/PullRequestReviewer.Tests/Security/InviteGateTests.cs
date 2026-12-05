// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Security;

/// <summary>Tests for <see cref="InviteGate"/> sessions, revocation, labels and its invite file.</summary>
[DebuggerDisplay("InviteGateTests")]
public sealed class InviteGateTests : IDisposable
{
    /// <summary>Most live sessions kept per invite.</summary>
    private const int MaxSessionsPerInvite = 10;

    /// <summary>Longest invite label kept.</summary>
    private const int MaxLabelChars = 60;

    /// <summary>A token longer than any real token.</summary>
    private const int OversizedTokenChars = 200;

    /// <summary>Raw invite token written into the invite files.</summary>
    private const string KnownToken = "prr_known-token";

    /// <summary>Collaborator label used in the tests.</summary>
    private const string Label = "alice";

    /// <summary>Invite file name.</summary>
    private const string InvitesFileName = "invites.json";

    /// <summary>Default browser session lifetime in days.</summary>
    private const int SessionDays = 7;

    /// <summary>Gets the start time of every test.</summary>
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Gets an invite lifetime shorter than a session.</summary>
    private static readonly TimeSpan ShortInvite = TimeSpan.FromDays(1);

    /// <summary>Gets a wait longer than <see cref="ShortInvite"/>.</summary>
    private static readonly TimeSpan PastShortInvite = TimeSpan.FromDays(2);

    /// <summary>Gets an invite lifetime longer than a session.</summary>
    private static readonly TimeSpan LongInvite = TimeSpan.FromDays(20);

    /// <summary>Gets a wait longer than a session but shorter than <see cref="LongInvite"/>.</summary>
    private static readonly TimeSpan PastSession = TimeSpan.FromDays(8);

    /// <summary>Gets how long an orphan session in a loaded file lasts.</summary>
    private static readonly TimeSpan OrphanSession = TimeSpan.FromDays(5);

    /// <summary>Temporary folder for invite files.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("prr-invites-").FullName;

    /// <summary>Gets the invite file path.</summary>
    private string InvitesPath => Path.Combine(_root, InvitesFileName);

    /// <inheritdoc />
    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(entry, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Verifies blank, oversized and unknown session tokens are refused everywhere.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Sessions_BlankOversizedOrUnknown_AreRefused()
    {
        using var gate = new InviteGate();
        var oversized = new string('a', OversizedTokenChars);

        await Assert.That(gate.TryValidateSession(" ", out _)).IsFalse();
        await Assert.That(gate.TryValidateSession(oversized, out _)).IsFalse();
        await Assert.That(gate.TryValidateSession("prs_unknown", out _)).IsFalse();
        await Assert.That(gate.IsSessionActive(" ")).IsFalse();
        await Assert.That(gate.IsSessionActive("abc")).IsFalse();
        await Assert.That(gate.EndSession(null)).IsFalse();
        await Assert.That(gate.EndSession(oversized)).IsFalse();
        await Assert.That(gate.EndSession("prs_unknown")).IsFalse();
        await Assert.That(gate.TryRedeemInvite("prr_unknown", out _, out _)).IsFalse();
        await Assert.That(InviteGate.DefaultSessionDays).IsEqualTo(SessionDays);
    }

    /// <summary>Verifies a short invite caps its session at the invite's expiry, and both stop working when it passes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Redeem_ShortInvite_SessionEndsWithInvite()
    {
        var clock = new ManualTimeProvider(Start);
        using var gate = new InviteGate(clock);
        var (_, token) = gate.MintInvite(Label, ShortInvite);

        await Assert.That(gate.TryRedeemInvite(token, out var session, out var label)).IsTrue();
        await Assert.That(label).IsEqualTo(Label);
        await Assert.That(gate.TryValidateSession(session, out var guest)).IsTrue();
        await Assert.That(gate.IsSessionActive(guest!.SessionHash)).IsTrue();

        clock.Advance(PastShortInvite);

        await Assert.That(gate.TryValidateSession(session, out _)).IsFalse();
        await Assert.That(gate.TryRedeemInvite(token, out _, out _)).IsFalse();
    }

    /// <summary>Verifies a session whose invite outlives it expires on its own, and is cleared when the invite is redeemed again.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Redeem_LongInvite_SessionExpiresFirstAndIsCleared()
    {
        var clock = new ManualTimeProvider(Start);
        using var gate = new InviteGate(clock);
        var (_, token) = gate.MintInvite(Label, LongInvite);
        _ = gate.TryRedeemInvite(token, out var first, out _);

        clock.Advance(PastSession);

        await Assert.That(gate.TryValidateSession(first, out _)).IsFalse();
        await Assert.That(gate.TryRedeemInvite(token, out var second, out _)).IsTrue();
        await Assert.That(gate.TryValidateSession(second, out _)).IsTrue();
    }

    /// <summary>Verifies only the newest sessions per invite are kept.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Redeem_ManyTimes_DropsOldestSessions()
    {
        var clock = new ManualTimeProvider(Start);
        using var gate = new InviteGate(clock);
        var (_, token) = gate.MintInvite(Label, lifetime: null);
        var sessions = new List<string>();
        for (var i = 0; i <= MaxSessionsPerInvite; i++)
        {
            _ = gate.TryRedeemInvite(token, out var session, out _);
            sessions.Add(session!);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        await Assert.That(gate.TryValidateSession(sessions[0], out _)).IsFalse();
        await Assert.That(gate.TryValidateSession(sessions[^1], out _)).IsTrue();
    }

    /// <summary>Verifies signing out, revoking one invite and revoking everything end the right sessions.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndRevokeAndRevokeAll_EndSessions()
    {
        using var gate = new InviteGate(TimeProvider.System, InvitesPath);
        var (first, firstToken) = gate.MintInvite(Label, TimeSpan.FromDays(-1));
        var (second, secondToken) = gate.MintInvite("bob", lifetime: null);
        var (unused, _) = gate.MintInvite("carol", lifetime: null);
        _ = gate.TryRedeemInvite(firstToken, out var firstSession, out _);
        _ = gate.TryRedeemInvite(secondToken, out var secondSession, out _);

        await Assert.That(gate.EndSession($" {firstSession} ")).IsTrue();
        await Assert.That(gate.TryValidateSession(firstSession, out _)).IsFalse();
        await Assert.That(gate.RevokeInvite("missing")).IsFalse();
        await Assert.That(gate.RevokeInvite(unused.Id)).IsTrue();
        await Assert.That(gate.RevokeInvite(second.Id)).IsTrue();
        await Assert.That(gate.TryValidateSession(secondSession, out _)).IsFalse();
        await Assert.That(gate.CurrentInvites.Count).IsEqualTo(1);

        gate.RevokeAll();

        await Assert.That(gate.CurrentInvites).IsEmpty();
        await Assert.That(gate.TryRedeemInvite(firstToken, out _, out _)).IsFalse();
        await Assert.That(first.ExpiresAt - first.CreatedAt).IsEqualTo(TimeSpan.FromDays(InviteGate.DefaultSessionDays));
    }

    /// <summary>Verifies labels lose control characters, are trimmed and capped, and blank labels get a neutral name.</summary>
    /// <param name="raw">Raw label.</param>
    /// <param name="expected">Expected label.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, "collaborator")]
    [Arguments("\n\t ", "collaborator")]
    [Arguments(" al\nice ", "al ice")]
    public async Task MintInvite_Label_IsCleaned(string? raw, string expected)
    {
        using var gate = new InviteGate();

        await Assert.That(gate.MintInvite(raw!, lifetime: null).Record.Label).IsEqualTo(expected);
    }

    /// <summary>Verifies long labels are cut to the limit, and disposing twice is safe.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MintInvite_LongLabel_IsCapped()
    {
        var gate = new InviteGate();

        await Assert.That(gate.MintInvite(new('x', MaxLabelChars + 1), lifetime: null).Record.Label.Length).IsEqualTo(MaxLabelChars);

        gate.Dispose();
        gate.Dispose();
        await Assert.That(() => gate.MintInvite(Label, lifetime: null)).Throws<ObjectDisposedException>();
    }

    /// <summary>Verifies an old invite file without expiry loads with the maximum lifetime, and a session whose invite is gone is cleared.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_OldFile_AddsExpiryAndClearsOrphanSessions(CancellationToken cancellationToken)
    {
        var created = TimeProvider.System.GetUtcNow().AddDays(-1);
        var json = $$"""
            {
              "invites": [{ "id": "abc", "label": "{{Label}}", "tokenHash": "{{Hash(KnownToken)}}", "createdAt": "{{created:O}}", "accessCount": 0 }],
              "sessions": [{ "sessionHash": "orphan", "inviteId": "gone", "label": "x", "expiresAt": "{{created.Add(OrphanSession):O}}" }]
            }
            """;
        await File.WriteAllTextAsync(InvitesPath, json, cancellationToken);

        using var gate = new InviteGate(TimeProvider.System, InvitesPath);

        await Assert.That(gate.CurrentInvites[0].ExpiresAt).IsEqualTo(created.Add(InviteGate.MaximumInviteLifetime));
        await Assert.That(gate.TryRedeemInvite(KnownToken, out _, out _)).IsTrue();
        await Assert.That(gate.IsSessionActive("orphan")).IsFalse();
    }

    /// <summary>Verifies damaged, empty and unreadable invite files start with no invites.</summary>
    /// <param name="content">File content.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("{ not json")]
    [Arguments("null")]
    public async Task Load_DamagedFile_StartsEmpty(string content, CancellationToken cancellationToken)
    {
        await File.WriteAllTextAsync(InvitesPath, content, cancellationToken);

        using var gate = new InviteGate(TimeProvider.System, InvitesPath);

        await Assert.That(gate.CurrentInvites).IsEmpty();
    }

    /// <summary>Verifies a file this user cannot read starts with no invites.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_UnreadableFile_StartsEmpty(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Skip.Test("File modes only stop non-root users on Unix.");
            return;
        }

        await File.WriteAllTextAsync(InvitesPath, "{}", cancellationToken);
        File.SetUnixFileMode(InvitesPath, UnixFileMode.None);

        using var gate = new InviteGate(TimeProvider.System, InvitesPath);

        await Assert.That(gate.CurrentInvites).IsEmpty();
    }

    /// <summary>Verifies a read error starts with no invites.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_ReadError_StartsEmpty()
    {
        // Reading /proc/self/mem from the start fails with an I/O error on Linux.
        if (!OperatingSystem.IsLinux())
        {
            Skip.Test("Needs Linux /proc.");
        }

        using var gate = new InviteGate(TimeProvider.System, "/proc/self/mem");

        await Assert.That(gate.CurrentInvites).IsEmpty();
    }

    /// <summary>Verifies invites keep working in memory when the file cannot be written.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Persist_WriteFails_KeepsWorkingInMemory(CancellationToken cancellationToken)
    {
        // The parent "folder" is a file, so the folder cannot be created.
        var blocker = Path.Combine(_root, "blocker");
        await File.WriteAllTextAsync(blocker, string.Empty, cancellationToken);
        using var blocked = new InviteGate(TimeProvider.System, Path.Combine(blocker, InvitesFileName));
        var (_, token) = blocked.MintInvite(Label, lifetime: null);

        await Assert.That(blocked.TryRedeemInvite(token, out _, out _)).IsTrue();

        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            return;
        }

        var readOnly = Directory.CreateDirectory(Path.Combine(_root, "read-only")).FullName;
        File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var denied = new InviteGate(TimeProvider.System, Path.Combine(readOnly, InvitesFileName));

        await Assert.That(denied.MintInvite(Label, lifetime: null).Record.Label).IsEqualTo(Label);
    }

    /// <summary>Computes the stored hash of a raw token.</summary>
    /// <param name="token">Raw token.</param>
    /// <returns>Lower-case SHA-256 hex.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
