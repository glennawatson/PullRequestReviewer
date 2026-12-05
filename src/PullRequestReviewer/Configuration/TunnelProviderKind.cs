// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Identifies the pluggable remote access provider managed by the host.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TunnelProviderKind>))]
public enum TunnelProviderKind
{
    /// <summary>Loopback access only with the remote guest interface disabled.</summary>
    LocalOnly = 0,

    /// <summary>Externally managed tunnel started by the user against the dedicated guest loopback port.</summary>
    External = 1,

    /// <summary>Ngrok HTTP tunnel (<c>ngrok http</c>) supporting persistent free domains and traffic policies.</summary>
    Ngrok = 2,

    /// <summary>Cloudflare Tunnel (<c>cloudflared</c>) supporting quick tunnels and named tunnels on Windows and Linux.</summary>
    Cloudflared = 3,

    /// <summary>Microsoft Dev Tunnels (<c>devtunnel host</c>) with GitHub login and cross-platform HTTPS endpoints.</summary>
    DevTunnel = 4,

    /// <summary>Tailscale private tailnet HTTPS proxy (<c>tailscale serve</c>).</summary>
    TailscaleServe = 5,

    /// <summary>Tailscale public HTTPS proxy (<c>tailscale funnel</c>) gated by application invite tokens.</summary>
    TailscaleFunnel = 6,

    /// <summary>Fast Reverse Proxy client (<c>frpc</c>) for self-hosted VPS or Pangolin setups.</summary>
    Frp = 7,

    /// <summary>Reverse SSH port forward (<c>ssh -N -R</c>) using built-in Windows and Linux OpenSSH.</summary>
    ReverseSsh = 8,

    /// <summary>Pure managed outbound WebSocket relay client connecting to a self-hosted ASP.NET Core relay.</summary>
    ManagedRelay = 9,
}
