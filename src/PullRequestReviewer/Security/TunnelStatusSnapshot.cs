// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Security;

/// <summary>Represents the observable snapshot of the opt-in remote tunnel controller.</summary>
/// <param name="State">The current tunnel run state.</param>
/// <param name="ActiveProvider">The active provider when running.</param>
/// <param name="PublicUrl">The HTTPS tunnel URL discovered from the provider, when known.</param>
/// <param name="SupportsServerSentEvents">Whether the active transport supports SSE streaming.</param>
/// <param name="StartedAt">When the tunnel was opened.</param>
/// <param name="AutoClosesAt">When the tunnel will automatically shut down.</param>
/// <param name="LastMessage">The most recent status or error message.</param>
[DebuggerDisplay("TunnelStatusSnapshot: {State} ({ActiveProvider}) {PublicUrl}")]
public sealed record TunnelStatusSnapshot(
    TunnelRunState State,
    TunnelProviderKind? ActiveProvider,
    string? PublicUrl,
    bool SupportsServerSentEvents,
    DateTimeOffset? StartedAt,
    DateTimeOffset? AutoClosesAt,
    string? LastMessage)
{
    /// <summary>Gets the initial stopped tunnel status.</summary>
    public static TunnelStatusSnapshot Stopped { get; } = new(
        TunnelRunState.Stopped,
        TunnelProviderKind.LocalOnly,
        null,
        true,
        null,
        null,
        "Remote tunnel is closed (loopback only).");
}
