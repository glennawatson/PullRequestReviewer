// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Persisted SHA-256 hashed browser session entry stored on disk.</summary>
/// <param name="SessionHash">Lowercase SHA-256 hex digest of the browser cookie value.</param>
/// <param name="InviteId">Originating invite identifier.</param>
/// <param name="Label">Collaborator label.</param>
/// <param name="ExpiresAt">UTC cookie expiration timestamp.</param>
[DebuggerDisplay("PersistedGuestSession: {Label} (Invite={InviteId})")]
internal sealed record PersistedGuestSession(
    string SessionHash,
    string InviteId,
    string Label,
    DateTimeOffset ExpiresAt);
