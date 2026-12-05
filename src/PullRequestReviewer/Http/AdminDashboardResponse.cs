// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Http;

/// <summary>Aggregates full administrative configuration, tunnel status, invites and audit entries for the Owner Admin UI.</summary>
/// <param name="Options">Current editable reviewer configuration (with secrets redacted).</param>
/// <param name="SettingsFilePath">Path on disk where owner settings are saved.</param>
/// <param name="OwnerLoopbackUrl">Dedicated owner admin URL.</param>
/// <param name="GuestLoopbackUrl">Dedicated guest tunnel target URL.</param>
/// <param name="Tunnel">Current tunnel snapshot.</param>
/// <param name="Providers">Detected tunnel provider availability across Windows/Linux.</param>
/// <param name="Invites">Active and historical guest invitations.</param>
/// <param name="AuditEntries">Recent security audit log entries.</param>
[DebuggerDisplay("AdminDashboardResponse: Tunnel={Tunnel.State}")]
public sealed record AdminDashboardResponse(
    ReviewerOptions Options,
    string SettingsFilePath,
    string OwnerLoopbackUrl,
    string GuestLoopbackUrl,
    TunnelStatusSnapshot Tunnel,
    IReadOnlyList<TunnelProviderAvailability> Providers,
    IReadOnlyList<InviteTokenDescriptor> Invites,
    IReadOnlyList<SecurityAuditEntry> AuditEntries);
