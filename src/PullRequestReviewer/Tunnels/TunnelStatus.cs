// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tunnels;

/// <summary>Snapshot of the active or stopped tunnel state broadcast over <see cref="TunnelHost.Status"/>.</summary>
/// <param name="IsOpen">Whether an external tunnel is currently active.</param>
/// <param name="Provider">Active or last-selected tunnel provider.</param>
/// <param name="PublicUri">Resolved public HTTPS URI when active.</param>
/// <param name="Message">Human-readable status detail.</param>
[DebuggerDisplay("TunnelStatus: Open={IsOpen}, Provider={Provider}, Uri={PublicUri}")]
public sealed record TunnelStatus(
    bool IsOpen,
    TunnelKind Provider,
    Uri? PublicUri,
    string Message)
{
    /// <summary>Gets the initial closed status.</summary>
    public static TunnelStatus Closed { get; } = new(false, TunnelKind.Cloudflare, null, "Localhost only (no tunnel open).");
}
