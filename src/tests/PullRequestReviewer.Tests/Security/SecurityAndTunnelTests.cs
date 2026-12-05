// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Tests.Security;

/// <summary>Verifies invitation hashing, single-use redemption, tunnel CLI builders and origin classification.</summary>
public sealed class SecurityAndTunnelTests
{
    /// <summary>Sample invitation lifetime in minutes.</summary>
    private const int InviteMinutes = 15;

    /// <summary>Sample session lifetime in hours.</summary>
    private const int SessionHours = 2;

    /// <summary>Verifies that a single-use invitation cannot be redeemed a second time, while the redeemed session stays valid.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryRedeemInviteForSession_SingleUseInvite_ConsumesInviteAndPreservesSession()
    {
        var service = new InviteTokenService(TimeProvider.System, "owner-secret-123");
        service.SetRemoteAccessEnabled(true);

        var minted = service.MintInvite("alice", TimeSpan.FromMinutes(InviteMinutes), maxUses: 1, "glennawatson/HyperPDFLibrary");

        var firstRedeem = service.TryRedeemInviteForSession(minted.SecretToken, TimeSpan.FromHours(SessionHours), out var sessionToken, out var principal);
        var secondRedeem = service.TryRedeemInviteForSession(minted.SecretToken, TimeSpan.FromHours(SessionHours), out _, out _);
        var sessionValid = service.TryValidateGuestCredential(sessionToken, consumeInviteIfDirect: false, out var validatedPrincipal);

        await Assert.That(firstRedeem).IsTrue();
        await Assert.That(secondRedeem).IsFalse();
        await Assert.That(sessionValid).IsTrue();
        await Assert.That(validatedPrincipal!.ScopedRepository).IsEqualTo("glennawatson/HyperPDFLibrary");
        await Assert.That(InviteTokenService.IsRepositoryPermittedForGuest(principal!, "glennawatson", "HyperPDFLibrary")).IsTrue();
        await Assert.That(InviteTokenService.IsRepositoryPermittedForGuest(principal!, "glennawatson", "OtherRepo")).IsFalse();
    }

    /// <summary>Verifies that requests arriving over loopback with Cloudflare or ngrok forwarding headers are never classified as direct local owner traffic.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsDirectLocalRequest_LoopbackSocketWithTunnelHeaders_ReturnsFalse()
    {
        var cleanLocal = RequestOriginClassifier.IsDirectLocalRequest(
            IPAddress.Loopback,
            "127.0.0.1:5179",
            static _ => false);

        var cloudflaredForwarded = RequestOriginClassifier.IsDirectLocalRequest(
            IPAddress.Loopback,
            "127.0.0.1:5179",
            static header => string.Equals(header, "Cf-Connecting-Ip", StringComparison.OrdinalIgnoreCase));

        var ngrokHost = RequestOriginClassifier.IsDirectLocalRequest(
            IPAddress.Loopback,
            "demo.ngrok-free.dev",
            static _ => false);

        await Assert.That(cleanLocal).IsTrue();
        await Assert.That(cloudflaredForwarded).IsFalse();
        await Assert.That(ngrokHost).IsFalse();
    }

    /// <summary>Verifies cross-platform CLI command construction for Dev Tunnels OAuth, ngrok OAuth and Cloudflare Quick Tunnels.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildCommand_DevTunnelNgrokAndCloudflared_IncludesExpectedSecurityArguments()
    {
        var guestUri = new Uri("http://127.0.0.1:5180");
        var options = new TunnelOptions
        {
            DevTunnelAccess = DevTunnelAccessMode.OrganisationOAuth,
            DevTunnelOrganisation = "reactiveui",
            NgrokDomain = "example.ngrok-free.dev",
            NgrokOAuthProvider = "github",
            AllowedEmails = ["reviewer@example.com"],
        };

        var devTunnelCmd = MicrosoftDevTunnelProvider.BuildCommand("devtunnel", guestUri, options);
        var ngrokCmd = NgrokTunnelProvider.BuildCommand("ngrok", guestUri, options);
        var cloudflareCmd = CloudflareTunnelProvider.BuildCommand("cloudflared", guestUri, options);

        await Assert.That(devTunnelCmd.Arguments).Contains("--org");
        await Assert.That(devTunnelCmd.Arguments).Contains("reactiveui");
        await Assert.That(ngrokCmd.Arguments).Contains("--oauth");
        await Assert.That(ngrokCmd.Arguments).Contains("github");
        await Assert.That(cloudflareCmd.Arguments).Contains("--allowed-mail");
    }
}
