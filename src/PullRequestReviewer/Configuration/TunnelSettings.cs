// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures optional tunnel providers, tokens and OAuth options.</summary>
/// <param name="Provider">Selected tunnel provider.</param>
/// <param name="PublicBaseUrl">Optional public base URL when running <see cref="TunnelKind.Manual"/> or a named domain.</param>
/// <param name="CloudflareTunnelToken">Optional Cloudflare Named Tunnel token (blank runs a zero-account Quick Tunnel).</param>
/// <param name="CloudflareAllowedEmails">Optional email allow-list passed to Cloudflare Quick Tunnels (<c>--allowed-mail</c>).</param>
/// <param name="NgrokAuthToken">Optional Ngrok auth token saved via <c>ngrok config add-authtoken</c>.</param>
/// <param name="NgrokDomain">Optional persistent Ngrok domain.</param>
/// <param name="NgrokOAuthProvider">Optional OAuth provider enforced at the Ngrok edge.</param>
/// <param name="DevTunnelAuth">Microsoft Dev Tunnels access mode.</param>
/// <param name="DevTunnelOrganization">Entra organisation identifier when <paramref name="DevTunnelAuth"/> is <see cref="DevTunnelAuthMode.OrganizationOAuth"/>.</param>
/// <param name="DevTunnelUseGitHubLogin"><see langword="true"/> to authenticate <c>devtunnel user login</c> with GitHub (<c>-g</c>).</param>
[DebuggerDisplay("TunnelSettings: {Provider}")]
public sealed record TunnelSettings(
    TunnelKind Provider,
    string? PublicBaseUrl,
    string? CloudflareTunnelToken,
    IReadOnlyList<string> CloudflareAllowedEmails,
    string? NgrokAuthToken,
    string? NgrokDomain,
    string? NgrokOAuthProvider,
    DevTunnelAuthMode DevTunnelAuth,
    string? DevTunnelOrganization,
    bool DevTunnelUseGitHubLogin)
{
    /// <summary>Gets the default <see cref="TunnelSettings"/> instance.</summary>
    public static TunnelSettings Default { get; } = new(
        TunnelKind.Cloudflare,
        PublicBaseUrl: null,
        CloudflareTunnelToken: null,
        CloudflareAllowedEmails: [],
        NgrokAuthToken: null,
        NgrokDomain: null,
        NgrokOAuthProvider: null,
        DevTunnelAuthMode.AnonymousWithAppInvite,
        DevTunnelOrganization: null,
        DevTunnelUseGitHubLogin: true);
}
