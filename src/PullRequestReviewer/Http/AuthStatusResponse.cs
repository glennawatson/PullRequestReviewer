// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Http;

/// <summary>Returned to the web UI to describe current session privileges, guest auth policy and catalog status.</summary>
/// <param name="Role">Current caller role (<c>Anonymous</c>, <c>Guest</c> or <c>Owner</c>).</param>
/// <param name="Label">Display name of the authenticated caller.</param>
/// <param name="ScopedRepository">Optional guest repository restriction.</param>
/// <param name="ExpiresAt">Optional guest session expiry.</param>
/// <param name="IsDirectLocalConnection">Whether the request arrived directly on the local owner loopback interface.</param>
/// <param name="RemoteAccessEnabled">Whether remote guest access is currently open.</param>
/// <param name="GuestAuthMode">Configured guest authentication policy.</param>
/// <param name="GitHubOAuthConfigured">Whether application-level GitHub OAuth sign-in is available.</param>
/// <param name="SupportsServerSentEvents">Whether the active transport supports SSE streaming.</param>
/// <param name="AllowedOrganisations">Configured GitHub organisations.</param>
/// <param name="AllowedPersonalOwners">Configured personal GitHub owners.</param>
[DebuggerDisplay("AuthStatusResponse: Role={Role}, RemoteEnabled={RemoteAccessEnabled}")]
public sealed record AuthStatusResponse(
    CallerRoleKind Role,
    string Label,
    string? ScopedRepository,
    DateTimeOffset? ExpiresAt,
    bool IsDirectLocalConnection,
    bool RemoteAccessEnabled,
    GuestAuthMode GuestAuthMode,
    bool GitHubOAuthConfigured,
    bool SupportsServerSentEvents,
    IReadOnlyList<string> AllowedOrganisations,
    IReadOnlyList<string> AllowedPersonalOwners);
