// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tunnels;

/// <summary>Describes installation and capability metadata for a registered <see cref="ITunnelProvider"/>.</summary>
/// <param name="Kind">Provider kind.</param>
/// <param name="DisplayName">Human-readable provider name.</param>
/// <param name="Installed">Whether the provider binary was found on the host.</param>
/// <param name="SupportsPersistentUrl">Whether the provider supports a permanent hostname.</param>
/// <param name="RequiresAccount">Whether an account is required on the host.</param>
/// <param name="SupportsCliAuth">Whether <see cref="TunnelHost.AuthorizeProviderAsync"/> can run a login/token command.</param>
[DebuggerDisplay("TunnelProviderInfo: {Kind} (Installed={Installed})")]
public sealed record TunnelProviderInfo(
    TunnelKind Kind,
    string DisplayName,
    bool Installed,
    bool SupportsPersistentUrl,
    bool RequiresAccount,
    bool SupportsCliAuth);
