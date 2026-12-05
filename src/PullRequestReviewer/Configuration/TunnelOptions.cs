// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures pluggable remote access providers across Linux, Windows and macOS.</summary>
[DebuggerDisplay("TunnelOptions: {DefaultProvider}")]
public sealed record TunnelOptions
{
    /// <summary>Default automatic shutoff window in minutes.</summary>
    private const int DefaultAutoCloseMinutesValue = 60;

    /// <summary>Default remote port bound on an SSH jump host when using <see cref="TunnelProviderKind.ReverseSsh"/>.</summary>
    private const int DefaultReverseSshRemotePortValue = 8080;

    /// <summary>Default invitation redemption window in minutes.</summary>
    private const int DefaultInvitationMinutesValue = 15;

    /// <summary>Default redeemed guest session duration in minutes.</summary>
    private const int DefaultGuestSessionMinutesValue = 120;

    /// <summary>Gets the default automatic shutoff window in minutes.</summary>
    public static int DefaultAutoCloseMinutes => DefaultAutoCloseMinutesValue;

    /// <summary>Gets the default remote port bound on an SSH jump host when using <see cref="TunnelProviderKind.ReverseSsh"/>.</summary>
    public static int DefaultReverseSshRemotePort => DefaultReverseSshRemotePortValue;

    /// <summary>Gets the default invitation redemption window in minutes.</summary>
    public static int DefaultInvitationMinutes => DefaultInvitationMinutesValue;

    /// <summary>Gets the default redeemed guest session duration in minutes.</summary>
    public static int DefaultGuestSessionMinutes => DefaultGuestSessionMinutesValue;

    /// <summary>Gets the default tunnel provider selected when opening remote access.</summary>
    public TunnelProviderKind DefaultProvider { get; init; } = TunnelProviderKind.External;

    /// <summary>Gets the <c>ngrok</c> executable name or path.</summary>
    public string NgrokExecutable { get; init; } = "ngrok";

    /// <summary>Gets an optional static ngrok domain (such as <c>your-name.ngrok-free.dev</c>).</summary>
    public string? NgrokDomain { get; init; }

    /// <summary>Gets an optional ngrok <c>traffic-policy.yml</c> path for cloud OAuth or IP gating.</summary>
    public string? NgrokTrafficPolicyFile { get; init; }

    /// <summary>Gets an optional OAuth provider passed to <c>ngrok http --oauth</c> (such as <c>github</c> or <c>microsoft</c>).</summary>
    public string? NgrokOAuthProvider { get; init; }

    /// <summary>Gets the <c>cloudflared</c> executable name or path.</summary>
    public string CloudflaredExecutable { get; init; } = "cloudflared";

    /// <summary>Gets the Microsoft <c>devtunnel</c> executable name or path.</summary>
    public string DevTunnelExecutable { get; init; } = "devtunnel";

    /// <summary>Gets the gateway OAuth access mode enforced when hosting a Microsoft Dev Tunnel.</summary>
    public DevTunnelAccessMode DevTunnelAccess { get; init; } = DevTunnelAccessMode.AnonymousWithAppAuth;

    /// <summary>Gets an optional GitHub or Microsoft organisation ID required when <see cref="DevTunnelAccess"/> is <see cref="DevTunnelAccessMode.OrganisationOAuth"/>.</summary>
    public string? DevTunnelOrganisation { get; init; }

    /// <summary>Gets the <c>tailscale</c> executable name or path.</summary>
    public string TailscaleExecutable { get; init; } = "tailscale";

    /// <summary>Gets the <c>frpc</c> executable name or path for self-hosted <c>frp</c> or Pangolin relays.</summary>
    public string FrpClientExecutable { get; init; } = "frpc";

    /// <summary>Gets an optional path to an <c>frpc.toml</c> configuration file when using <see cref="TunnelProviderKind.Frp"/>.</summary>
    public string? FrpConfigPath { get; init; }

    /// <summary>Gets the OpenSSH <c>ssh</c> executable name or path for <see cref="TunnelProviderKind.ReverseSsh"/>.</summary>
    public string SshExecutable { get; init; } = "ssh";

    /// <summary>Gets the SSH destination (<c>user@vps.example.com</c>) when using <see cref="TunnelProviderKind.ReverseSsh"/>.</summary>
    public string? ReverseSshDestination { get; init; }

    /// <summary>Gets the remote port bound on the SSH server when using <see cref="TunnelProviderKind.ReverseSsh"/>.</summary>
    public int ReverseSshRemotePort { get; init; } = DefaultReverseSshRemotePortValue;

    /// <summary>Gets the outbound WebSocket relay endpoint (<c>wss://relay.example.com/connect</c>) for <see cref="TunnelProviderKind.ManagedRelay"/>.</summary>
    public string? ManagedRelayEndpoint { get; init; }

    /// <summary>Gets the installation bearer credential used to authenticate with <see cref="ManagedRelayEndpoint"/>.</summary>
    public string? ManagedRelayToken { get; init; }

    /// <summary>Gets the public base URL advertised for external/manual tunnels, named tunnels or static domains.</summary>
    public string? ConfiguredPublicUrl { get; init; }

    /// <summary>Gets an optional named Cloudflare or Microsoft Dev Tunnel identifier.</summary>
    public string? NamedTunnel { get; init; }

    /// <summary>Gets optional email addresses passed via <c>--allowed-mail</c> on Cloudflare or <c>--oauth-allow-email</c> on ngrok.</summary>
    public IReadOnlyList<string> AllowedEmails { get; init; } = [];

    /// <summary>Gets the default invitation redemption lifetime in minutes.</summary>
    public int DefaultInviteExpiryMinutes { get; init; } = DefaultInvitationMinutesValue;

    /// <summary>Gets the default authenticated guest session lifetime in minutes after redeeming an invite.</summary>
    public int DefaultSessionExpiryMinutes { get; init; } = DefaultGuestSessionMinutesValue;

    /// <summary>Gets the automatic shutoff window in minutes after opening remote access.</summary>
    public int AutoCloseMinutes { get; init; } = DefaultAutoCloseMinutesValue;
}
