// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Security;

/// <summary>Checks the listener, <c>Host</c> and <c>Origin</c> of every request, signs the caller in, and keeps collaborators out of Admin Mode.</summary>
[DebuggerDisplay("CallerAccessMiddleware")]
public sealed class CallerAccessMiddleware
{
    /// <summary>Audit category for request checks.</summary>
    private const string AuditCategory = "access";

    /// <summary>Paths a signed-out collaborator may load: the sign-in pages and their assets.</summary>
    private static readonly HashSet<string> PublicPaths =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "/healthz", "/invite", "/auth/redeem", "/auth/logout", "/app.css", "/invite.js", "/favicon.svg", "/favicon.ico",
        "/icon-192.png", "/icon-512.png", "/apple-touch-icon.png",
    ];

    /// <summary>Next middleware in the pipeline.</summary>
    private readonly RequestDelegate _next;

    /// <summary>Invite gate service.</summary>
    private readonly InviteGate _inviteGate;

    /// <summary>Listener ports fixed at start-up.</summary>
    private readonly ListenerPorts _ports;

    /// <summary>Tunnel host, for the public origin.</summary>
    private readonly TunnelHost _tunnelHost;

    /// <summary>Settings store, for the configured public base URL.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Security audit log.</summary>
    private readonly SecurityAuditLog _auditLog;

    /// <summary>Initializes a new instance of the <see cref="CallerAccessMiddleware"/> class.</summary>
    /// <param name="next">Next pipeline delegate.</param>
    /// <param name="inviteGate">Invite gate service.</param>
    /// <param name="ports">Listener ports.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="auditLog">Security audit log.</param>
    public CallerAccessMiddleware(
        RequestDelegate next,
        InviteGate inviteGate,
        ListenerPorts ports,
        TunnelHost tunnelHost,
        ReviewerSettingsStore settingsStore,
        SecurityAuditLog auditLog)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(inviteGate);
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(tunnelHost);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(auditLog);
        _next = next;
        _inviteGate = inviteGate;
        _ports = ports;
        _tunnelHost = tunnelHost;
        _settingsStore = settingsStore;
        _auditLog = auditLog;
    }

    /// <summary>Runs the checks, then the rest of the pipeline when they pass.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>A task representing pipeline execution.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (await RejectUntrustedRequestAsync(context).ConfigureAwait(false))
        {
            return;
        }

        var path = context.Request.Path.HasValue ? context.Request.Path.Value : "/";
        var caller = RequestAccessHelpers.ResolveCaller(context, _inviteGate, _ports);
        context.Items[typeof(RequestCaller)] = caller;
        context.User = RequestAccessHelpers.CreatePrincipal(caller);

        if (PublicPaths.Contains(path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (!caller.IsAuthenticated)
        {
            if (context.Request.Cookies.ContainsKey(RequestAccessHelpers.SessionCookieName))
            {
                Audit(context, "session.rejected", "Session cookie is unknown, expired or revoked.");
            }

            await WriteSignInRequiredAsync(context, path).ConfigureAwait(false);
            return;
        }

        if (IsAdminPath(path) && !caller.IsLocalOwner)
        {
            Audit(context, $"invite:{caller.InviteId} ({caller.Label})", "admin.blocked", $"Collaborator requested {path}.");
            await WriteTextAsync(context, StatusCodes.Status403Forbidden, "Admin Mode is only available to the owner on this machine.").ConfigureAwait(false);
            return;
        }

        await _next(context).ConfigureAwait(false);
    }

    /// <summary>Checks whether <paramref name="path"/> targets an owner-only route.</summary>
    /// <param name="path">Request path.</param>
    /// <returns><see langword="true"/> when owner-only.</returns>
    private static bool IsAdminPath(string path) =>
        path.Equals("/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/admin", StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes a short plain-text response.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="statusCode">HTTP status code.</param>
    /// <param name="message">Message.</param>
    /// <returns>A task representing the write.</returns>
    private static Task WriteTextAsync(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(message, context.RequestAborted);
    }

    /// <summary>Writes a 401 for API and SignalR calls, or the sign-in page for browser navigation.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="path">Request path.</param>
    /// <returns>A task representing the response write.</returns>
    private static Task WriteSignInRequiredAsync(HttpContext context, string path)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync(SignInPage.Render(showError: context.Request.Query.ContainsKey("inviteError")), context.RequestAborted);
    }

    /// <summary>Rejects requests from an unknown listener, a rebinding <c>Host</c> on the owner port, or a foreign <c>Origin</c>.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns><see langword="true"/> when a response was written and the request must stop.</returns>
    private async Task<bool> RejectUntrustedRequestAsync(HttpContext context)
    {
        var ownerListener = RequestAccessHelpers.IsOwnerListener(context, _ports);
        if (!ownerListener && !RequestAccessHelpers.IsGuestListener(context, _ports))
        {
            Audit(context, "listener.rejected", $"Request on unexpected local port {context.Connection.LocalPort}.");
            await WriteTextAsync(context, StatusCodes.Status404NotFound, "Not found.").ConfigureAwait(false);
            return true;
        }

        if (ownerListener && !RequestAccessHelpers.IsLoopbackHost(context.Request.Host.Host))
        {
            Audit(context, "host.rejected", $"Owner port received Host '{context.Request.Host.Value}'.");
            await WriteTextAsync(context, StatusCodes.Status400BadRequest, "The owner page only answers to localhost.").ConfigureAwait(false);
            return true;
        }

        var publicOrigin = RequestAccessHelpers.PublicOrigin(_tunnelHost.Current, _settingsStore.Current);
        if (!RequestAccessHelpers.IsAllowedOrigin(context, _ports, publicOrigin))
        {
            Audit(context, "origin.rejected", $"Origin '{context.Request.Headers.Origin}' for {context.Request.Method} {context.Request.Path}.");
            await WriteTextAsync(context, StatusCodes.Status403Forbidden, "Cross-site requests are not allowed.").ConfigureAwait(false);
            return true;
        }

        return false;
    }

    /// <summary>Records a refused request from an unidentified caller.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="action">What was refused.</param>
    /// <param name="detail">Why.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Audit(HttpContext context, string action, string detail) => Audit(context, "anonymous", action, detail);

    /// <summary>Records a refused request.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="actor">Who made it.</param>
    /// <param name="action">What was refused.</param>
    /// <param name="detail">Why.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Audit(HttpContext context, string actor, string action, string detail) =>
        _auditLog.Record(
            AuditCategory,
            action,
            AuditOutcomes.Denied,
            actor,
            RequestAccessHelpers.DescribeSource(context, _ports),
            context.Request.Path.Value,
            detail);
}
