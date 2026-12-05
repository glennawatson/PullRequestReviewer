// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Security.Claims;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Security;

/// <summary>Static helpers for distinguishing direct localhost owner requests from tunneled collaborator requests.</summary>
public static class RequestAccessHelpers
{
    /// <summary>HTTP Bearer scheme prefix.</summary>
    private const string BearerPrefix = "Bearer ";

    /// <summary>Reverse-proxy and tunnel headers whose presence proves a loopback socket was forwarded from outside.</summary>
    private static readonly string[] TunnelForwardingHeaders =
    [
        "Cf-Connecting-Ip",
        "Cf-Ray",
        "X-Forwarded-For",
        "X-Forwarded-Host",
        "X-Forwarded-Proto",
        "Forwarded",
        "X-Real-Ip",
        "X-Original-Host",
        "X-Tunnel-Authorization",
    ];

    /// <summary>Gets the name of the HTTP-only cookie carrying a redeemed collaborator session token.</summary>
    public static string SessionCookieName => "prr_session";

    /// <summary>Gets the claim type storing the caller role (<c>owner</c> or <c>guest</c>).</summary>
    public static string RoleClaimType => "prr:role";

    /// <summary>Gets the role claim value assigned to the direct localhost owner.</summary>
    public static string OwnerRoleValue => "owner";

    /// <summary>Gets the role claim value assigned to an invited collaborator.</summary>
    public static string GuestRoleValue => "guest";

    /// <summary>Resolves the <see cref="RequestCaller"/> for <paramref name="context"/>.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate validating collaborator cookies and bearer tokens.</param>
    /// <returns>Resolved <see cref="RequestCaller"/>.</returns>
    public static RequestCaller ResolveCaller(HttpContext context, InviteGate inviteGate)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inviteGate);

        if (IsDirectLoopbackOwner(context))
        {
            return new(IsLocalOwner: true, IsAuthenticated: true, OwnerRoleValue);
        }

        if (context.Request.Cookies.TryGetValue(SessionCookieName, out var cookieValue)
            && inviteGate.TryValidateSession(cookieValue, out var cookieLabel))
        {
            return new(IsLocalOwner: false, IsAuthenticated: true, cookieLabel);
        }

        return TryExtractBearerToken(context) is { } bearerToken
            && inviteGate.TryValidateInviteToken(bearerToken, out var bearerLabel)
            ? new(IsLocalOwner: false, IsAuthenticated: true, bearerLabel)
            : new(IsLocalOwner: false, IsAuthenticated: false, "anonymous");
    }

    /// <summary>Creates a <see cref="ClaimsPrincipal"/> representing an authenticated <paramref name="caller"/>.</summary>
    /// <param name="caller">Authenticated caller.</param>
    /// <returns>Claims principal for ASP.NET Core and Blazor Server.</returns>
    public static ClaimsPrincipal CreatePrincipal(RequestCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.IsAuthenticated)
        {
            return new(new ClaimsIdentity());
        }

        var role = caller.IsLocalOwner ? OwnerRoleValue : GuestRoleValue;
        Claim[] claims =
        [
            new(ClaimTypes.Name, caller.Label),
            new(RoleClaimType, role),
        ];

        return new(new ClaimsIdentity(claims, authenticationType: "PullRequestReviewer"));
    }

    /// <summary>Writes the long-lived HTTP-only session cookie after opening a collaborator invite link.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="sessionToken">Issued session token.</param>
    /// <param name="now">Current UTC timestamp.</param>
    public static void IssueSessionCookie(HttpContext context, string sessionToken, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionToken);

        var options = new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = true, Path = "/", Expires = now.AddDays(InviteGate.DefaultSessionDays) };
        context.Response.Cookies.Append(SessionCookieName, sessionToken, options);
    }

    /// <summary>Formats a full shareable collaborator invite URL using the active tunnel URI or configured public base URL.</summary>
    /// <param name="tunnelStatus">Current tunnel status.</param>
    /// <param name="settings">Current settings.</param>
    /// <param name="secretToken">Raw collaborator invite token.</param>
    /// <returns>Complete invite URL.</returns>
    public static string BuildInviteUrl(TunnelStatus tunnelStatus, ReviewerSettings settings, string secretToken)
    {
        ArgumentNullException.ThrowIfNull(tunnelStatus);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretToken);

        var baseUri = tunnelStatus.PublicUri
            ?? TunnelSessionHelpers.TryParseConfiguredUri(settings.Tunnel.PublicBaseUrl)
            ?? BuildLocalOrigin(settings);

        return $"{baseUri.ToString().TrimEnd('/')}/invite/{Uri.EscapeDataString(secretToken)}";
    }

    /// <summary>Builds the localhost HTTP origin URI for <paramref name="settings"/>.</summary>
    /// <param name="settings">Reviewer settings.</param>
    /// <returns>Loopback HTTP URI.</returns>
    public static Uri BuildLocalOrigin(ReviewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var port = settings.ListenPort > 0 ? settings.ListenPort : ReviewerSettings.DefaultListenPort;
        return new(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}"));
    }

    /// <summary>Extracts a <c>Bearer</c> token from the HTTP <c>Authorization</c> header when present.</summary>
    /// <param name="context">HTTP context.</param>
    /// <returns>Trimmed bearer token or <see langword="null"/>.</returns>
    private static string? TryExtractBearerToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? header[BearerPrefix.Length..].Trim()
            : null;
    }

    /// <summary>Checks whether <paramref name="context"/> arrived directly over loopback with zero forwarding headers.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns><see langword="true"/> when the caller is the local machine owner.</returns>
    private static bool IsDirectLoopbackOwner(HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is not null && !IPAddress.IsLoopback(remoteIp))
        {
            return false;
        }

        foreach (var header in TunnelForwardingHeaders)
        {
            if (context.Request.Headers.ContainsKey(header))
            {
                return false;
            }
        }

        return IsLoopbackHost(context.Request.Host.Host);
    }

    /// <summary>Checks whether the HTTP <c>Host</c> header targets localhost rather than a public tunnel domain.</summary>
    /// <param name="host">Host header name without port.</param>
    /// <returns><see langword="true"/> when empty or loopback.</returns>
    private static bool IsLoopbackHost(string? host) =>
        string.IsNullOrWhiteSpace(host)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "[::1]", StringComparison.OrdinalIgnoreCase);
}
