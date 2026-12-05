// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Root persisted payload containing hashed invites and active guest sessions.</summary>
/// <param name="Invites">Stored hashed invitations.</param>
/// <param name="Sessions">Stored hashed browser sessions.</param>
[DebuggerDisplay("PersistedInviteStore: Invites={Invites.Count}, Sessions={Sessions.Count}")]
internal sealed record PersistedInviteStore(
    IReadOnlyList<PersistedInviteEntry> Invites,
    IReadOnlyList<PersistedGuestSession> Sessions);
