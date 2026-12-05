// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Security.Claims;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Security;

/// <summary>Decides who a request comes from. The listener port decides the role; request headers never do.</summary>
public static class RequestAccessHelpers
{
    /// <summary>Gets the name of the session cookie. The <c>__Host-</c> prefix makes browsers require Secure, Path=/ and no Domain.</summary>
    public static string SessionCookieName => "__Host-prr_session";

    /// <summary>Gets the claim type storing the caller role (<c>owner</c> or <c>guest</c>).</summary>
    public static string RoleClaimType => "prr:role";

    /// <summary>Gets the claim type storing the collaborator invite ID.</summary>
    public static string InviteIdClaimType => "prr:invite";

    /// <summary>Gets the claim type storing the collaborator session hash.</summary>
    public static string SessionHashClaimType => "prr:session";

    /// <summary>Gets the role claim value assigned to the machine owner.</summary>
    public static string OwnerRoleValue => "owner";

    /// <summary>Gets the role claim value assigned to an invited collaborator.</summary>
    public static string GuestRoleValue => "guest";

    /// <summary>Checks whether the request arrived on the owner listener.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="ports">Listener ports.</param>
    /// <returns><see langword="true"/> for the owner port.</returns>
    public static bool IsOwnerListener(HttpContext context, ListenerPorts ports)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ports);
        return context.Connection.LocalPort == ports.OwnerPort;
    }

    /// <summary>Checks whether the request arrived on the collaborator listener that tunnels forward to.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="ports">Listener ports.</param>
    /// <returns><see langword="true"/> for the guest port.</returns>
    public static bool IsGuestListener(HttpContext context, ListenerPorts ports)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ports);
        return context.Connection.LocalPort == ports.GuestPort;
    }

    /// <summary>Resolves the <see cref="RequestCaller"/> for <paramref name="context"/>.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate validating collaborator session cookies.</param>
    /// <param name="ports">Listener ports.</param>
    /// <returns>Owner on the owner port with a loopback host, a collaborator with a live cookie on the guest port, otherwise anonymous.</returns>
    public static RequestCaller ResolveCaller(HttpContext context, InviteGate inviteGate, ListenerPorts ports)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inviteGate);

        if (IsOwnerListener(context, ports))
        {
            // A non-loopback Host on the owner port means a DNS rebinding attempt from a web page, not the owner.
            return IsLoopbackHost(context.Request.Host.Host) ? RequestCaller.Owner : RequestCaller.Anonymous;
        }

        if (!IsGuestListener(context, ports))
        {
            return RequestCaller.Anonymous;
        }

        return context.Request.Cookies.TryGetValue(SessionCookieName, out var cookieValue)
            && inviteGate.TryValidateSession(cookieValue, out var guest)
            ? new(IsLocalOwner: false, IsAuthenticated: true, guest.Label, guest.InviteId, guest.SessionHash)
            : RequestCaller.Anonymous;
    }

    /// <summary>Creates a <see cref="ClaimsPrincipal"/> for <paramref name="caller"/>.</summary>
    /// <param name="caller">Resolved caller.</param>
    /// <returns>Claims principal for ASP.NET Core and Blazor Server.</returns>
    public static ClaimsPrincipal CreatePrincipal(RequestCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.IsAuthenticated)
        {
            return new(new ClaimsIdentity());
        }

        var claims = new List<Claim> { new(ClaimTypes.Name, caller.Label), new(RoleClaimType, caller.IsLocalOwner ? OwnerRoleValue : GuestRoleValue) };

        if (caller.InviteId is { } inviteId)
        {
            claims.Add(new(InviteIdClaimType, inviteId));
        }

        if (caller.SessionHash is { } sessionHash)
        {
            claims.Add(new(SessionHashClaimType, sessionHash));
        }

        return new(new ClaimsIdentity(claims, authenticationType: "PullRequestReviewer", ClaimTypes.Name, RoleClaimType));
    }

    /// <summary>Maps a signed-in user to the <see cref="ReviewRequester"/> used for review limits and ownership.</summary>
    /// <param name="user">Signed-in user.</param>
    /// <returns>The owner, a collaborator, or <see langword="null"/> when signed out.</returns>
    public static ReviewRequester? ToRequester(ClaimsPrincipal? user)
    {
        if (user?.Identity is not { IsAuthenticated: true })
        {
            return null;
        }

        var role = user.FindFirst(RoleClaimType)?.Value;
        if (string.Equals(role, OwnerRoleValue, StringComparison.Ordinal))
        {
            return ReviewRequester.Owner;
        }

        var inviteId = user.FindFirst(InviteIdClaimType)?.Value;
        return string.Equals(role, GuestRoleValue, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(inviteId)
            ? ReviewRequester.Guest(inviteId, user.Identity.Name ?? "collaborator")
            : null;
    }

    /// <summary>Checks the browser <c>Origin</c> header so another web site cannot drive this app through the user's browser.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="ports">Listener ports.</param>
    /// <param name="publicOrigin">Public tunnel origin, when sharing.</param>
    /// <returns><see langword="true"/> when no <c>Origin</c> was sent or it is this app's own origin.</returns>
    public static bool IsAllowedOrigin(HttpContext context, ListenerPorts ports, Uri? publicOrigin)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ports);

        var origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        if (!WebUriParser.TryParse(origin, out var originUri))
        {
            return false;
        }

        // The owner page only trusts itself. Tunnels may keep the public Host or rewrite it to the loopback address,
        // so the collaborator port accepts either form.
        return IsOwnerListener(context, ports)
            ? IsLoopbackHost(originUri.Host) && originUri.Port == ports.OwnerPort
            : HostEquals(originUri.Host, context.Request.Host.Host)
                || HostEquals(originUri.Host, FirstForwardedHost(context))
                || (publicOrigin is not null && HostEquals(originUri.Host, publicOrigin.Host))
                || (IsLoopbackHost(originUri.Host) && originUri.Port == ports.GuestPort);
    }

    /// <summary>Checks whether <paramref name="host"/> names the local machine.</summary>
    /// <param name="host">Host name without port.</param>
    /// <returns><see langword="true"/> for <c>localhost</c>, <c>127.0.0.1</c> and <c>::1</c>.</returns>
    public static bool IsLoopbackHost(string? host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
        || string.Equals(host, "::1", StringComparison.Ordinal)
        || string.Equals(host, "[::1]", StringComparison.Ordinal);

    /// <summary>Writes the session cookie after a collaborator redeems an invite.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="sessionToken">Issued session token.</param>
    /// <param name="now">Current UTC timestamp.</param>
    public static void IssueSessionCookie(HttpContext context, string sessionToken, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionToken);

        var options = CreateCookieOptions();
        options.Expires = now.AddDays(InviteGate.DefaultSessionDays);
        context.Response.Cookies.Append(SessionCookieName, sessionToken, options);
    }

    /// <summary>Deletes the session cookie.</summary>
    /// <param name="context">Current HTTP context.</param>
    public static void ClearSessionCookie(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Delete(SessionCookieName, CreateCookieOptions());
    }

    /// <summary>Formats a shareable invite link. The token goes after <c>#</c>, so browsers never send it to the tunnel or the server in a URL.</summary>
    /// <param name="tunnelStatus">Current tunnel status.</param>
    /// <param name="settings">Current settings.</param>
    /// <param name="guestOrigin">Loopback origin of the collaborator listener, used when no tunnel is open.</param>
    /// <param name="secretToken">Raw collaborator invite token.</param>
    /// <returns>Complete invite URL.</returns>
    public static string BuildInviteUrl(TunnelStatus tunnelStatus, ReviewerSettings settings, Uri guestOrigin, string secretToken)
    {
        ArgumentNullException.ThrowIfNull(tunnelStatus);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(guestOrigin);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretToken);

        var baseUri = PublicOrigin(tunnelStatus, settings) ?? guestOrigin;
        return $"{baseUri.GetLeftPart(UriPartial.Authority)}/invite#{secretToken}";
    }

    /// <summary>Gets the public origin collaborators use: the open tunnel URL, or the configured public base URL.</summary>
    /// <param name="tunnelStatus">Current tunnel status.</param>
    /// <param name="settings">Current settings.</param>
    /// <returns>Public origin, or <see langword="null"/> when there is none.</returns>
    public static Uri? PublicOrigin(TunnelStatus tunnelStatus, ReviewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(tunnelStatus);
        ArgumentNullException.ThrowIfNull(settings);
        return tunnelStatus.PublicUri ?? TunnelSessionHelpers.TryParseConfiguredUri(settings.Tunnel.PublicBaseUrl);
    }

    /// <summary>Describes where a request came from for the audit log.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="ports">Listener ports.</param>
    /// <returns>Listener, socket address and any client address claimed by a tunnel header.</returns>
    public static string DescribeSource(HttpContext context, ListenerPorts ports)
    {
        ArgumentNullException.ThrowIfNull(context);
        var listener = IsOwnerListener(context, ports) ? "owner-port" : "guest-port";
        var claimed = context.Request.Headers["Cf-Connecting-Ip"].ToString();
        if (string.IsNullOrEmpty(claimed))
        {
            claimed = context.Request.Headers["X-Forwarded-For"].ToString();
        }

        // Forwarded addresses are only claims made by the tunnel or the client; they are logged, never trusted.
        return string.IsNullOrEmpty(claimed)
            ? string.Create(CultureInfo.InvariantCulture, $"{listener} {context.Connection.RemoteIpAddress}")
            : string.Create(CultureInfo.InvariantCulture, $"{listener} {context.Connection.RemoteIpAddress} (forwarded for {claimed})");
    }

    /// <summary>Builds the cookie options shared by issue and delete.</summary>
    /// <returns>HTTP-only, Secure, SameSite=Strict options for path <c>/</c>.</returns>
    private static CookieOptions CreateCookieOptions() =>
        new() { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Strict, Secure = true, Path = "/" };

    /// <summary>Compares two host names, ignoring case.</summary>
    /// <param name="left">First host.</param>
    /// <param name="right">Second host.</param>
    /// <returns><see langword="true"/> when both are set and equal.</returns>
    private static bool HostEquals(string? left, string? right) =>
        !string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right) && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the host name from the first <c>X-Forwarded-Host</c> value.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>Host name without port, or <see langword="null"/>.</returns>
    private static string? FirstForwardedHost(HttpContext context)
    {
        var value = context.Request.Headers["X-Forwarded-Host"].ToString();
        return string.IsNullOrWhiteSpace(value) ? null : new HostString(value.Split(',')[0].Trim()).Host;
    }
}
