// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Tests.Tunnels;

/// <summary>Tests for <see cref="ITunnelProvider"/> implementations, <see cref="TunnelHost"/> observables, and <see cref="InviteGate"/>.</summary>
[DebuggerDisplay("TunnelHostAndInviteGateTests")]
public sealed class TunnelHostAndInviteGateTests
{
    /// <summary>Expected access count after two collaborator sign-ins.</summary>
    private const int ExpectedMultiUseCount = 2;

    /// <summary>Days an invite lasts when no lifetime is given.</summary>
    private const int DefaultInviteDays = 7;

    /// <summary>Requested lifetime far over the cap.</summary>
    private const int OverlongInviteDays = 365;

    /// <summary>Length of an oversized token.</summary>
    private const int OversizedTokenChars = 10_000;

    /// <summary>Verifies <see cref="CliProcessHelpers.TryExtractHttpsUri"/> skips vendor documentation URLs and returns the live tunnel endpoint.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryExtractHttpsUri_CloudflareBannerAndEndpoint_ExtractsTunnelEndpointOnly(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var docsUri = CliProcessHelpers.TryExtractHttpsUri("See https://developers.cloudflare.com/cloudflare-one/ terms");
        var tunnelUri = CliProcessHelpers.TryExtractHttpsUri("INF |  https://swift-panda-42.trycloudflare.com  |");
        Uri expectedUri = new("https://swift-panda-42.trycloudflare.com");

        await Assert.That(docsUri).IsNull();
        await Assert.That(tunnelUri).IsEqualTo(expectedUri);
    }

    /// <summary>Verifies <see cref="TunnelHost.StartAsync"/> launches the configured provider and publishes the discovered public URL on <see cref="TunnelHost.Status"/>.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAsync_CloudflareQuickTunnel_PublishesOpenStatusAndLogs(CancellationToken cancellationToken)
    {
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-tun-{Guid.NewGuid():N}.json");
        try
        {
            var runner = new FakeProcessRunner(
                static (_, _) => new ProcessResult(0, string.Empty, string.Empty),
                ["INF +------------------------------------------------------------+", "INF |  https://demo-review.trycloudflare.com  |"]);

            var seed = ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { Provider = TunnelKind.Cloudflare } };
            using var store = new ReviewerSettingsStore(seed, tempConfig);
            await using var host = new TunnelHost(store, runner);

            var status = await host.StartAsync(TunnelKind.Cloudflare, cancellationToken);
            Uri expectedPublicUri = new("https://demo-review.trycloudflare.com");

            await Assert.That(status.IsOpen).IsTrue();
            await Assert.That(status.PublicUri).IsEqualTo(expectedPublicUri);

            // The tunnel must target the collaborator port, never the owner port.
            var tunnelArgs = string.Join(' ', runner.Invocations[^1].Arguments);
            await Assert.That(tunnelArgs).Contains($"127.0.0.1:{ReviewerSettings.DefaultGuestListenPort}");
            await Assert.That(tunnelArgs).DoesNotContain($":{ReviewerSettings.DefaultListenPort}");

            var closed = await host.StopAsync(cancellationToken);
            await Assert.That(closed.IsOpen).IsFalse();
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }

    /// <summary>Verifies collaborator invitations stay reusable across sessions and restarts until explicitly revoked.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InviteGate_ReusablePersistenceAndRevoke_AllowsOngoingAccessUntilRevoked(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var persistPath = Path.Combine(Path.GetTempPath(), $"prr-invites-{Guid.NewGuid():N}.json");
        try
        {
            string secretToken;
            string firstSession;
            string inviteId;

            using (var gate = new InviteGate(TimeProvider.System, persistPath))
            {
                var (record, raw) = gate.MintInvite("bob", lifetime: null);
                inviteId = record.Id;
                secretToken = raw;

                var firstOk = gate.TryRedeemInvite(secretToken, out var sessionOne, out var labelOne);
                await Assert.That(firstOk).IsTrue();
                await Assert.That(labelOne).IsEqualTo("bob");
                firstSession = sessionOne!;
            }

            using var reloadedGate = new InviteGate(TimeProvider.System, persistPath);
            await Assert.That(reloadedGate.TryValidateSession(firstSession, out _)).IsTrue();

            var secondOk = reloadedGate.TryRedeemInvite(secretToken, out var sessionTwo, out _);
            await Assert.That(secondOk).IsTrue();
            await Assert.That(reloadedGate.CurrentInvites[0].AccessCount).IsEqualTo(ExpectedMultiUseCount);

            var revoked = reloadedGate.RevokeInvite(inviteId);
            await Assert.That(revoked).IsTrue();
            await Assert.That(reloadedGate.TryValidateSession(firstSession, out _)).IsFalse();
            await Assert.That(reloadedGate.TryValidateSession(sessionTwo, out _)).IsFalse();
            await Assert.That(reloadedGate.TryRedeemInvite(secretToken, out _, out _)).IsFalse();
        }
        finally
        {
            if (File.Exists(persistPath))
            {
                File.Delete(persistPath);
            }
        }
    }

    /// <summary>Verifies every invite expires: no lifetime means seven days and long lifetimes are capped at thirty.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MintInvite_Lifetime_DefaultsAndIsCapped()
    {
        using var gate = new InviteGate(TimeProvider.System);

        var (defaulted, _) = gate.MintInvite("a", lifetime: null);
        var (capped, _) = gate.MintInvite("b", TimeSpan.FromDays(OverlongInviteDays));

        await Assert.That(defaulted.ExpiresAt!.Value - defaulted.CreatedAt).IsEqualTo(TimeSpan.FromDays(DefaultInviteDays));
        await Assert.That(capped.ExpiresAt!.Value - capped.CreatedAt).IsEqualTo(InviteGate.MaximumInviteLifetime);
    }

    /// <summary>Verifies signing out ends that session on the server while other sessions from the invite keep working.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndSession_SignedOutSession_StopsValidating()
    {
        using var gate = new InviteGate(TimeProvider.System);
        var (_, token) = gate.MintInvite("carol", lifetime: null);
        _ = gate.TryRedeemInvite(token, out var first, out _);
        _ = gate.TryRedeemInvite(token, out var second, out _);

        await Assert.That(gate.EndSession(first)).IsTrue();
        await Assert.That(gate.TryValidateSession(first, out _)).IsFalse();
        await Assert.That(gate.TryValidateSession(second, out var guest)).IsTrue();
        await Assert.That(gate.IsSessionActive(guest!.SessionHash)).IsTrue();
    }

    /// <summary>Verifies an oversized token is rejected before hashing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryRedeemInvite_OversizedToken_ReturnsFalse()
    {
        using var gate = new InviteGate(TimeProvider.System);

        string oversized = new('a', OversizedTokenChars);

        await Assert.That(gate.TryRedeemInvite(oversized, out _, out _)).IsFalse();
    }
}
