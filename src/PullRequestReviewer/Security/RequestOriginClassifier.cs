// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;

namespace PullRequestReviewer.Security;

/// <summary>Distinguishes direct local PC loopback traffic from traffic forwarded through a local reverse tunnel.</summary>
public static class RequestOriginClassifier
{
    /// <summary>Bracketed IPv6 loopback host literal.</summary>
    private const string IpV6LoopbackBracketed = "[::1]";

    /// <summary>Headers injected by Cloudflare, Dev Tunnels, Tailscale, nginx, frp or WebSocket relays.</summary>
    private static readonly string[] ProxyIndicatorHeaders =
    [
        "Cf-Connecting-Ip",
        "Cf-Ray",
        "Cf-Visitor",
        "X-Forwarded-For",
        "X-Forwarded-Host",
        "X-Forwarded-Proto",
        "X-Forwarded-Scheme",
        "X-Original-For",
        "X-Original-Host",
        "Forwarded",
        "Tailscale-User-Login",
        "X-Tunnel-Authorization",
    ];

    /// <summary>
    /// Determines whether an HTTP request arrived directly from the local PC without passing through a reverse proxy or tunnel.
    /// </summary>
    /// <param name="remoteIp">The socket remote IP address (<c>null</c> on in-memory test servers counts as loopback).</param>
    /// <param name="hostHeader">The HTTP <c>Host</c> header without port, or full <c>Host</c> value.</param>
    /// <param name="hasHeader">Predicate testing whether a request header name is present.</param>
    /// <returns><see langword="true"/> only when the socket is loopback, the host is loopback, and no tunnel header is present.</returns>
    public static bool IsDirectLocalRequest(
        IPAddress? remoteIp,
        string? hostHeader,
        Func<string, bool> hasHeader)
    {
        ArgumentNullException.ThrowIfNull(hasHeader);

        if (remoteIp is not null && !IPAddress.IsLoopback(remoteIp))
        {
            return false;
        }

        if (!IsLoopbackHostHeader(hostHeader))
        {
            return false;
        }

        foreach (var headerName in ProxyIndicatorHeaders)
        {
            if (hasHeader(headerName))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether the HTTP <c>Host</c> header names <c>localhost</c>, <c>127.0.0.1</c> or <c>[::1]</c>.</summary>
    /// <param name="hostHeader">The raw <c>Host</c> header.</param>
    /// <returns><see langword="true"/> when loopback; otherwise, <see langword="false"/>.</returns>
    public static bool IsLoopbackHostHeader(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return false;
        }

        var trimmed = hostHeader.AsSpan().Trim();
        if (trimmed.StartsWith(IpV6LoopbackBracketed, StringComparison.Ordinal))
        {
            return trimmed.Length == IpV6LoopbackBracketed.Length || trimmed[IpV6LoopbackBracketed.Length] == ':';
        }

        var colon = trimmed.IndexOf(':');
        var hostOnly = colon >= 0 ? trimmed[..colon] : trimmed;

        return hostOnly.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || hostOnly.Equals("127.0.0.1", StringComparison.Ordinal);
    }
}
