// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Http;

/// <summary>Admin request to open a tunnel or start one-click sharing with an optional invitation.</summary>
/// <param name="Provider">Selected remote access provider.</param>
/// <param name="AutoCloseMinutes">Optional automatic shutoff duration in minutes.</param>
/// <param name="PublicBaseUrl">Optional public base URL when using <see cref="TunnelProviderKind.External"/>.</param>
/// <param name="GuestLabel">Label for a newly minted invitation when sharing.</param>
/// <param name="InviteExpiryMinutes">Lifetime of the invitation before redemption.</param>
/// <param name="MaxUses">Maximum redemptions permitted for the invitation.</param>
/// <param name="ScopedRepository">Optional <c>owner/repo</c> scope restriction.</param>
[DebuggerDisplay("ShareTunnelRequest: Provider={Provider}, Guest={GuestLabel}")]
public sealed record ShareTunnelRequest(
    TunnelProviderKind? Provider,
    int? AutoCloseMinutes,
    string? PublicBaseUrl,
    string? GuestLabel,
    int? InviteExpiryMinutes,
    int? MaxUses,
    string? ScopedRepository);
