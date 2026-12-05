// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="RequestAccessHelpers"/>.</summary>
[DebuggerDisplay("RequestAccessHelpersTests")]
public sealed class RequestAccessHelpersTests
{
    /// <summary>Owner listener port.</summary>
    private const int OwnerPort = 5180;

    /// <summary>Collaborator listener port.</summary>
    private const int GuestPort = 5181;

    /// <summary>Some other port.</summary>
    private const int OtherPort = 9999;

    /// <summary>Loopback host name.</summary>
    private const string Loopback = "localhost";

    /// <summary>Public tunnel host.</summary>
    private const string PublicHost = "reviews.example.com";

    /// <summary>Gets the listener ports.</summary>
    private static ListenerPorts Ports => new(OwnerPort, GuestPort);

    /// <summary>Verifies the owner port only trusts a loopback Host, and any other port is anonymous.</summary>
    /// <param name="port">Port the request arrived on.</param>
    /// <param name="host">Host header.</param>
    /// <param name="isOwner">Whether the caller is the owner.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerPort, Loopback, true)]
    [Arguments(OwnerPort, "[::1]", true)]
    [Arguments(OwnerPort, "evil.example.com", false)]
    [Arguments(OtherPort, Loopback, false)]
    [Arguments(GuestPort, Loopback, false)]
    public async Task ResolveCaller_ByPortAndHost(int port, string host, bool isOwner)
    {
        using var gate = new InviteGate(TimeProvider.System);
        var context = CreateContext(port, host);

        var caller = RequestAccessHelpers.ResolveCaller(context, gate, Ports);

        await Assert.That(caller.IsLocalOwner).IsEqualTo(isOwner);
        await Assert.That(caller.IsAuthenticated).IsEqualTo(isOwner);
    }

    /// <summary>Verifies signed-in users map to the owner or a collaborator, and anything incomplete maps to nobody.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ToRequester_MapsClaims()
    {
        var guest = RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, "alice", "inv-1", "hash"));
        var unnamedGuest = Principal(new Claim(RequestAccessHelpers.RoleClaimType, RequestAccessHelpers.GuestRoleValue), new Claim(RequestAccessHelpers.InviteIdClaimType, "inv-2"));

        await Assert.That(RequestAccessHelpers.ToRequester(null)).IsNull();
        await Assert.That(RequestAccessHelpers.ToRequester(new())).IsNull();
        await Assert.That(RequestAccessHelpers.ToRequester(RequestAccessHelpers.CreatePrincipal(RequestCaller.Anonymous))).IsNull();
        await Assert.That(RequestAccessHelpers.ToRequester(RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner))!.IsOwner).IsTrue();
        await Assert.That(RequestAccessHelpers.ToRequester(guest)!.Label).IsEqualTo("alice");
        await Assert.That(RequestAccessHelpers.ToRequester(unnamedGuest)!.Label).IsEqualTo("collaborator");
        await Assert.That(RequestAccessHelpers.ToRequester(Principal(new Claim(RequestAccessHelpers.RoleClaimType, RequestAccessHelpers.GuestRoleValue)))).IsNull();
        await Assert.That(RequestAccessHelpers.ToRequester(Principal(new Claim(RequestAccessHelpers.InviteIdClaimType, "inv-3")))).IsNull();
    }

    /// <summary>Verifies which browser origins each listener accepts.</summary>
    /// <param name="port">Port the request arrived on.</param>
    /// <param name="origin">Origin header.</param>
    /// <param name="forwardedHost">X-Forwarded-Host header.</param>
    /// <param name="usePublicOrigin">Whether a tunnel address is known.</param>
    /// <param name="expected">Whether the origin is allowed.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerPort, "", "", false, true)]
    [Arguments(OwnerPort, "not a url", "", false, false)]
    [Arguments(OwnerPort, "http://localhost:5180", "", false, true)]
    [Arguments(OwnerPort, "http://localhost:5181", "", false, false)]
    [Arguments(OwnerPort, "https://evil.example.com:5180", "", false, false)]
    [Arguments(GuestPort, "https://127.0.0.1:5181", "", false, true)]
    [Arguments(GuestPort, "https://app.internal", "", false, true)]
    [Arguments(GuestPort, "https://fwd.example.com", "fwd.example.com:443, other", false, true)]
    [Arguments(GuestPort, "https://reviews.example.com", "", true, true)]
    [Arguments(GuestPort, "https://reviews.example.com", "", false, false)]
    [Arguments(GuestPort, "https://evil.example.com", "", true, false)]
    [Arguments(GuestPort, "https://127.0.0.1:5180", "", false, false)]
    [Arguments(GuestPort, "https://other.example.com", " ", false, false)]
    public async Task IsAllowedOrigin_ByListener(int port, string origin, string forwardedHost, bool usePublicOrigin, bool expected)
    {
        var context = CreateContext(port, "app.internal");
        context.Request.Headers.Origin = origin;
        context.Request.Headers["X-Forwarded-Host"] = forwardedHost;

        var allowed = RequestAccessHelpers.IsAllowedOrigin(context, Ports, usePublicOrigin ? new Uri($"https://{PublicHost}") : null);

        await Assert.That(allowed).IsEqualTo(expected);
    }

    /// <summary>Verifies a request with no Host never matches a host-based origin check.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsAllowedOrigin_NoHost_IsRefused()
    {
        var context = CreateContext(GuestPort, string.Empty);
        context.Request.Headers.Origin = "https://anything.example.com";

        await Assert.That(RequestAccessHelpers.IsAllowedOrigin(context, Ports, null)).IsFalse();
    }

    /// <summary>Verifies invite links use the open tunnel, then the configured public address, then the local listener, and keep the token after #.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildInviteUrl_PrefersPublicAddress()
    {
        var guestOrigin = new Uri($"http://127.0.0.1:{GuestPort}");
        var open = TunnelStatus.Closed with { IsOpen = true, PublicUri = new("https://tunnel.example.com/some/path") };
        var configured = ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { PublicBaseUrl = PublicHost } };

        await Assert.That(RequestAccessHelpers.BuildInviteUrl(open, ReviewerSettings.Default, guestOrigin, "tok")).IsEqualTo("https://tunnel.example.com/invite#tok");
        await Assert.That(RequestAccessHelpers.BuildInviteUrl(TunnelStatus.Closed, configured, guestOrigin, "tok")).IsEqualTo($"https://{PublicHost}/invite#tok");
        await Assert.That(RequestAccessHelpers.BuildInviteUrl(TunnelStatus.Closed, ReviewerSettings.Default, guestOrigin, "tok")).IsEqualTo($"http://127.0.0.1:{GuestPort}/invite#tok");
    }

    /// <summary>Verifies the audit source names the listener and logs any forwarded address without trusting it.</summary>
    /// <param name="port">Port the request arrived on.</param>
    /// <param name="header">Forwarding header name, or empty.</param>
    /// <param name="expected">Expected description.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerPort, "", "owner-port 10.0.0.1")]
    [Arguments(GuestPort, "Cf-Connecting-Ip", "guest-port 10.0.0.1 (forwarded for 203.0.113.9)")]
    [Arguments(GuestPort, "X-Forwarded-For", "guest-port 10.0.0.1 (forwarded for 203.0.113.9)")]
    public async Task DescribeSource_NamesListenerAndForwardedAddress(int port, string header, string expected)
    {
        var context = CreateContext(port, Loopback);
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");
        if (header.Length > 0)
        {
            context.Request.Headers[header] = "203.0.113.9";
        }

        await Assert.That(RequestAccessHelpers.DescribeSource(context, Ports)).IsEqualTo(expected);
    }

    /// <summary>Verifies the session cookie is written and cleared with strict options.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SessionCookie_IssueAndClear()
    {
        var issue = CreateContext(GuestPort, Loopback);
        var clear = CreateContext(GuestPort, Loopback);

        RequestAccessHelpers.IssueSessionCookie(issue, "session-token", DateTimeOffset.UnixEpoch);
        RequestAccessHelpers.ClearSessionCookie(clear);

        var issued = issue.Response.Headers.SetCookie.ToString();
        await Assert.That(issued).Contains("session-token");
        await Assert.That(issued).Contains("samesite=strict");
        await Assert.That(issued).Contains("httponly");
        await Assert.That(clear.Response.Headers.SetCookie.ToString()).Contains("expires=Thu, 01 Jan 1970");
    }

    /// <summary>Creates a request context.</summary>
    /// <param name="port">Local port.</param>
    /// <param name="host">Host header.</param>
    /// <returns>Context.</returns>
    private static DefaultHttpContext CreateContext(int port, string host)
    {
        var context = new DefaultHttpContext();
        context.Connection.LocalPort = port;
        context.Request.Host = new(host);
        return context;
    }

    /// <summary>Creates a signed-in principal with <paramref name="claims"/>.</summary>
    /// <param name="claims">Claims.</param>
    /// <returns>Principal.</returns>
    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));
}
