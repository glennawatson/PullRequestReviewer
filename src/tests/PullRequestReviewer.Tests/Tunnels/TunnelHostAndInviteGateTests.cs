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

            var status = await host.StartAsync(new("http://127.0.0.1:5180"), TunnelKind.Cloudflare, cancellationToken);
            Uri expectedPublicUri = new("https://demo-review.trycloudflare.com");

            await Assert.That(status.IsOpen).IsTrue();
            await Assert.That(status.PublicUri).IsEqualTo(expectedPublicUri);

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
}
