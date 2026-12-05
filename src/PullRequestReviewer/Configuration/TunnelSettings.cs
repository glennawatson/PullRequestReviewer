// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures optional tunnel providers, tokens and OAuth options.</summary>
[DebuggerDisplay("TunnelSettings: {Provider}")]
public sealed record TunnelSettings
{
    /// <summary>Default invite link validity in minutes.</summary>
    private const int DefaultInviteMinutesValue = 30;

    /// <summary>Gets the default invite link validity in minutes.</summary>
    public static int DefaultInviteMinutes => DefaultInviteMinutesValue;

    /// <summary>Gets the selected tunnel provider.</summary>
    public TunnelKind Provider { get; init; } = TunnelKind.Cloudflare;

    /// <summary>Gets an optional public base URL when running <see cref="TunnelKind.Manual"/> or a named domain.</summary>
    public string? PublicBaseUrl { get; init; }

    /// <summary>Gets an optional Cloudflare Named Tunnel token (when blank, Cloudflare runs a zero-account Quick Tunnel).</summary>
    public string? CloudflareTunnelToken { get; init; }

    /// <summary>Gets an optional email allow-list passed to Cloudflare Quick Tunnels (<c>--allowed-mail</c>).</summary>
    public IReadOnlyList<string> CloudflareAllowedEmails { get; init; } = [];

    /// <summary>Gets an optional ngrok auth token saved via <c>ngrok config add-authtoken</c>.</summary>
    public string? NgrokAuthToken { get; init; }

    /// <summary>Gets an optional persistent ngrok domain (for example <c>your-name.ngrok-free.dev</c>).</summary>
    public string? NgrokDomain { get; init; }

    /// <summary>Gets an optional OAuth provider enforced at the ngrok edge (for example <c>github</c> or <c>microsoft</c>).</summary>
    public string? NgrokOAuthProvider { get; init; }

    /// <summary>Gets the Microsoft Dev Tunnels access mode.</summary>
    public DevTunnelAuthMode DevTunnelAuth { get; init; } = DevTunnelAuthMode.AnonymousWithAppInvite;

    /// <summary>Gets the Entra organisation identifier when <see cref="DevTunnelAuth"/> is <see cref="DevTunnelAuthMode.OrganizationOAuth"/>.</summary>
    public string? DevTunnelOrganization { get; init; }

    /// <summary>Gets a value indicating whether <c>devtunnel user login</c> uses GitHub (<c>-g</c>) instead of Microsoft Entra.</summary>
    public bool DevTunnelUseGitHubLogin { get; init; } = true;

    /// <summary>Gets the default expiry in minutes for minted single-use share links.</summary>
    public int InviteExpiryMinutes { get; init; } = DefaultInviteMinutesValue;
}
