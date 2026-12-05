// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Identifies the tunnel provider forwarding external HTTPS traffic to the local web app.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TunnelKind>))]
public enum TunnelKind
{
    /// <summary>External tunnel managed manually outside the application.</summary>
    Manual = 0,

    /// <summary>Cloudflare Quick Tunnel or Named Tunnel (<c>cloudflared</c>).</summary>
    Cloudflare = 1,

    /// <summary>Ngrok HTTP tunnel with persistent free or paid domain (<c>ngrok</c>).</summary>
    Ngrok = 2,

    /// <summary>Microsoft Dev Tunnels cross-platform CLI (<c>devtunnel</c>).</summary>
    DevTunnel = 3,

    /// <summary>Tailscale Serve for private tailnet HTTPS (<c>tailscale serve</c>).</summary>
    TailscaleServe = 4,

    /// <summary>Tailscale Funnel for public HTTPS (<c>tailscale funnel</c>).</summary>
    TailscaleFunnel = 5,
}
