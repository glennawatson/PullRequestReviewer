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
    /// <summary>Invite lifetime in minutes for redemption tests.</summary>
    private const int InviteLifetimeMinutes = 30;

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

            using var store = new ReviewerSettingsStore(new() { Tunnel = new() { Provider = TunnelKind.Cloudflare } }, tempConfig);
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

    /// <summary>Verifies single-use invitations redeem exactly once and revocation invalidates the resulting guest session.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InviteGate_SingleUseRedeemAndRevoke_EnforcesOneTimeUseAndRevocation(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var gate = new InviteGate();

        var (record, secretToken) = gate.MintInvite("bob", TimeSpan.FromMinutes(InviteLifetimeMinutes));

        var firstRedeem = gate.TryRedeemInvite(secretToken, out var sessionCookie, out var guestLabel);
        var secondRedeem = gate.TryRedeemInvite(secretToken, out _, out _);

        await Assert.That(firstRedeem).IsTrue();
        await Assert.That(guestLabel).IsEqualTo("bob");
        await Assert.That(secondRedeem).IsFalse();
        await Assert.That(gate.TryValidateSession(sessionCookie, out _)).IsTrue();

        var revoked = gate.RevokeInvite(record.Id);
        await Assert.That(revoked).IsTrue();
        await Assert.That(gate.TryValidateSession(sessionCookie, out _)).IsFalse();
    }
}
