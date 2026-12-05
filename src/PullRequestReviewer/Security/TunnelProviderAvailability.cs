// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Security;

/// <summary>Describes whether a remote access provider is ready to run on the current Windows, Linux or macOS host.</summary>
/// <param name="Provider">The tunnel provider kind.</param>
/// <param name="DisplayName">Human-readable provider name.</param>
/// <param name="IsAvailable">Whether the binary or required configuration was found on this machine.</param>
/// <param name="SupportsServerSentEvents">Whether the transport streams SSE reliably without proxy buffering.</param>
/// <param name="ResolvedDetail">The resolved binary path or endpoint when available.</param>
/// <param name="SetupHint">Platform-appropriate install or configuration guidance.</param>
[DebuggerDisplay("TunnelProviderAvailability: {Provider} Available={IsAvailable}")]
public sealed record TunnelProviderAvailability(
    TunnelProviderKind Provider,
    string DisplayName,
    bool IsAvailable,
    bool SupportsServerSentEvents,
    string? ResolvedDetail,
    string SetupHint);
