// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Persisted SHA-256 hashed invite entry stored on disk.</summary>
/// <param name="Id">Short invite identifier.</param>
/// <param name="Label">Collaborator label.</param>
/// <param name="TokenHash">Lowercase SHA-256 hex digest of the raw invite token.</param>
/// <param name="CreatedAt">UTC creation timestamp.</param>
/// <param name="ExpiresAt">UTC expiration timestamp; files written before expiry was required leave it out, which loads as <see langword="default"/>.</param>
/// <param name="AccessCount">Redemption and API access count.</param>
/// <param name="LastUsedAt">Optional UTC timestamp of last use.</param>
[DebuggerDisplay("PersistedInviteEntry: {Id} ({Label})")]
internal sealed record PersistedInviteEntry(
    string Id,
    string Label,
    string TokenHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    int AccessCount,
    DateTimeOffset? LastUsedAt);
