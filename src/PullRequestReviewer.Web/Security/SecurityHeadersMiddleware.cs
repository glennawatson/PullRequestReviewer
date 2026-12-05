// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Web.Security;

/// <summary>Adds browser security headers to every response.</summary>
[DebuggerDisplay("SecurityHeadersMiddleware")]
public sealed class SecurityHeadersMiddleware
{
    /// <summary>
    /// Content Security Policy. Only this app's own scripts, styles and connections are allowed, nothing inline, and
    /// no page may frame it. Blazor Server does not add <c>frame-ancestors</c> on its own.
    /// </summary>
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; "
        + "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>Header value that limits referrers and cross-origin access to this app's own origin.</summary>
    private const string SameOrigin = "same-origin";

    /// <summary>Next middleware in the pipeline.</summary>
    private readonly RequestDelegate _next;

    /// <summary>Initializes a new instance of the <see cref="SecurityHeadersMiddleware"/> class.</summary>
    /// <param name="next">Next pipeline delegate.</param>
    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    /// <summary>Sets the headers, then runs the rest of the pipeline.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>A task representing pipeline execution.</returns>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";

        // Not "no-referrer": under that policy browsers send "Origin: null" on the app's own form posts, which the
        // origin check must refuse, so invites could never be redeemed. Other sites still get no referrer.
        headers["Referrer-Policy"] = SameOrigin;
        headers["Cross-Origin-Opener-Policy"] = SameOrigin;
        headers["Cross-Origin-Resource-Policy"] = SameOrigin;
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

        // Pages show private run output and settings; never let a browser or proxy store them.
        headers.CacheControl = "no-store";
        return _next(context);
    }
}
