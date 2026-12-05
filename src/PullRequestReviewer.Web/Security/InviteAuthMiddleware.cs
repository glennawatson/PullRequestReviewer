// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Security;

/// <summary>HTTP middleware enforcing collaborator invite authentication on tunneled traffic and restricting Admin Mode to localhost.</summary>
[DebuggerDisplay("InviteAuthMiddleware")]
public sealed class InviteAuthMiddleware
{
    /// <summary>Next middleware in the pipeline.</summary>
    private readonly RequestDelegate _next;

    /// <summary>Invite gate service.</summary>
    private readonly InviteGate _inviteGate;

    /// <summary>Initializes a new instance of the <see cref="InviteAuthMiddleware"/> class.</summary>
    /// <param name="next">Next pipeline delegate.</param>
    /// <param name="inviteGate">Invite gate service.</param>
    public InviteAuthMiddleware(RequestDelegate next, InviteGate inviteGate)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(inviteGate);
        _next = next;
        _inviteGate = inviteGate;
    }

    /// <summary>Evaluates caller identity, blocks unauthenticated external visitors, and guards <c>/admin</c> routes.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>A task representing pipeline execution.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path.Value ?? "/";
        if (IsPublicPath(path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var caller = RequestAccessHelpers.ResolveCaller(context, _inviteGate);
        context.Items[typeof(RequestCaller)] = caller;
        context.User = RequestAccessHelpers.CreatePrincipal(caller);

        if (!caller.IsAuthenticated)
        {
            await WriteUnauthenticatedResponseAsync(context, path).ConfigureAwait(false);
            return;
        }

        if (IsAdminPath(path) && !caller.IsLocalOwner)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("Admin Mode is restricted to direct localhost connections.", context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await _next(context).ConfigureAwait(false);
    }

    /// <summary>Checks whether <paramref name="path"/> is accessible prior to invite authentication.</summary>
    /// <param name="path">Request path.</param>
    /// <returns><see langword="true"/> for invite sign-in, health check, and static icon/stylesheet assets.</returns>
    private static bool IsPublicPath(string path) =>
        path.Equals("/healthz", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/invite/", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/redeem", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/app.css", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/favicon.svg", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/icon-192.png", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/icon-512.png", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/apple-touch-icon.png", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether <paramref name="path"/> targets an owner-only Admin Mode route.</summary>
    /// <param name="path">Request path.</param>
    /// <returns><see langword="true"/> when owner-only.</returns>
    private static bool IsAdminPath(string path) =>
        path.Equals("/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/admin", StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes either a 401 response for API/SignalR paths or the static HTML collaborator sign-in gate for browser navigation.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="path">Request path.</param>
    /// <returns>A task representing the response write.</returns>
    private static Task WriteUnauthenticatedResponseAsync(HttpContext context, string path)
    {
        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        var hasError = context.Request.Query.ContainsKey("inviteError");
        var errorBanner = hasError
            ? "<div class=\"banner banner-error\">That collaborator invite token is invalid, expired, or has been revoked.</div>"
            : string.Empty;

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "text/html; charset=utf-8";
        var html = $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>PullRequestReviewer - Collaborator Access</title>
              <link rel="icon" type="image/svg+xml" href="/favicon.svg" />
              <link rel="stylesheet" href="/app.css" />
            </head>
            <body>
              <div class="app-shell">
                <header class="topbar">
                  <div class="brand">
                    <img src="/favicon.svg" alt="" />
                    <span>PullRequestReviewer</span>
                  </div>
                  <span class="badge badge-warn">Invite Required</span>
                </header>
                <main class="workspace" style="max-width: 480px; margin-top: 48px;">
                  <section class="card">
                    <h1 class="card-title">Collaborator Sign-In</h1>
                    <p class="muted">
                      Open the collaborator link shared by the host, or paste your reusable
                      <span class="mono">prr_...</span> token to save a browser session cookie.
                    </p>
                    {{errorBanner}}
                    <form method="post" action="/auth/redeem" style="display: flex; flex-direction: column; gap: 12px;">
                      <div class="field">
                        <label for="token">Collaborator Token</label>
                        <input id="token" name="token" type="password" placeholder="prr_..." autocomplete="off" required />
                      </div>
                      <button type="submit" class="btn btn-primary">Unlock Reviewer</button>
                    </form>
                  </section>
                </main>
              </div>
            </body>
            </html>
            """;

        return context.Response.WriteAsync(html, context.RequestAborted);
    }
}
