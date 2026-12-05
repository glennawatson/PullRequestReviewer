// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web.Models;

namespace PullRequestReviewer.Web;

/// <summary>Authenticates Owner vs Guest HTTP callers and enforces dual-port and reverse-proxy isolation.</summary>
[DebuggerDisplay("WebRequestAuthenticator")]
internal sealed class WebRequestAuthenticator
{
    /// <summary>Cookie name holding the local owner session secret.</summary>
    internal const string OwnerCookieName = "prr_owner";

    /// <summary>Cookie name holding the redeemed guest session secret.</summary>
    internal const string GuestCookieName = "prr_guest";

    /// <summary>Bearer prefix in HTTP Authorization headers.</summary>
    private const string BearerPrefix = "Bearer ";

    /// <summary>Settings store supplying active port and OAuth policies.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Invite and session verification service.</summary>
    private readonly InviteTokenService _inviteService;

    /// <summary>Initializes a new instance of the <see cref="WebRequestAuthenticator"/> class.</summary>
    /// <param name="settingsStore">The active reviewer settings store.</param>
    /// <param name="inviteService">The invite token service.</param>
    public WebRequestAuthenticator(ReviewerSettingsStore settingsStore, InviteTokenService inviteService)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(inviteService);
        _settingsStore = settingsStore;
        _inviteService = inviteService;
    }

    /// <summary>Checks whether <paramref name="caller"/> is allowed to view or review <paramref name="owner"/>/<paramref name="repo"/>.</summary>
    /// <param name="caller">The resolved caller.</param>
    /// <param name="owner">The target repository owner.</param>
    /// <param name="repo">The target repository name.</param>
    /// <returns><see langword="true"/> when authorized; otherwise, <see langword="false"/>.</returns>
    internal static bool CanAccessRepository(ResolvedCaller caller, string owner, string repo)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return false;
        }

        if (caller.Role == CallerRoleKind.Owner || string.IsNullOrWhiteSpace(caller.ScopedRepository))
        {
            return true;
        }

        return string.Equals(caller.ScopedRepository, $"{owner}/{repo}", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sets an <c>HttpOnly; SameSite=Strict</c> session cookie on <paramref name="httpContext"/>.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <param name="cookieName">The cookie name.</param>
    /// <param name="secretValue">The opaque token value.</param>
    /// <param name="expiresAt">Optional expiration timestamp.</param>
    internal static void WriteSessionCookie(
        HttpContext httpContext,
        string cookieName,
        string secretValue,
        DateTimeOffset? expiresAt)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var isHttps = httpContext.Request.IsHttps
            || string.Equals(httpContext.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);

        httpContext.Response.Cookies.Append(
            cookieName,
            secretValue,
            new CookieOptions { HttpOnly = true, Secure = isHttps, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/", Expires = expiresAt });
    }

    /// <summary>Deletes both owner and guest session cookies.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    internal static void ClearSessionCookies(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var options = new CookieOptions { Path = "/" };
        httpContext.Response.Cookies.Delete(OwnerCookieName, options);
        httpContext.Response.Cookies.Delete(GuestCookieName, options);
    }

    /// <summary>Resolves the privilege tier of <paramref name="httpContext"/>.</summary>
    /// <param name="httpContext">The incoming HTTP context.</param>
    /// <param name="consumeDirectInvite">Whether a direct <c>Authorization: Bearer prr_...</c> header consumes one use.</param>
    /// <returns>The resolved caller identity.</returns>
    internal ResolvedCaller ResolveCaller(HttpContext httpContext, bool consumeDirectInvite)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var options = _settingsStore.CurrentOptions;
        var localPort = httpContext.Connection.LocalPort;
        var onDedicatedGuestPort = localPort > 0
            && options.OwnerPort != options.GuestPort
            && localPort == options.GuestPort;

        var isDirectLocal = !onDedicatedGuestPort
            && RequestOriginClassifier.IsDirectLocalRequest(
                httpContext.Connection.RemoteIpAddress,
                httpContext.Request.Headers.Host.ToString(),
                httpContext.Request.Headers.ContainsKey);

        var bearer = ExtractBearerToken(httpContext);
        if (isDirectLocal)
        {
            var ownerCandidate = bearer ?? ReadCookie(httpContext, OwnerCookieName);
            if (_inviteService.VerifyOwnerToken(ownerCandidate))
            {
                return new(CallerRoleKind.Owner, "local-owner", ScopedRepository: null, ExpiresAt: null, IsDirectLocalConnection: true);
            }
        }

        var guestCandidate = bearer ?? ReadCookie(httpContext, GuestCookieName);
        return _inviteService.TryValidateGuestCredential(guestCandidate, consumeDirectInvite, out var guest)
            ? new(CallerRoleKind.Guest, guest.Label, guest.ScopedRepository, guest.ExpiresAt, isDirectLocal)
            : new(CallerRoleKind.Anonymous, "anonymous", ScopedRepository: null, ExpiresAt: null, isDirectLocal);
    }

    /// <summary>Extracts a <c>Bearer</c> token from the HTTP <c>Authorization</c> header when present.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <returns>Bearer token string or <see langword="null"/>.</returns>
    private static string? ExtractBearerToken(HttpContext context)
    {
        var raw = context.Request.Headers.Authorization.ToString();
        return raw.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? raw[BearerPrefix.Length..].Trim()
            : null;
    }

    /// <summary>Reads a named request cookie when non-empty.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="cookieName">Cookie name.</param>
    /// <returns>Cookie value or <see langword="null"/>.</returns>
    private static string? ReadCookie(HttpContext context, string cookieName) =>
        context.Request.Cookies.TryGetValue(cookieName, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
}
