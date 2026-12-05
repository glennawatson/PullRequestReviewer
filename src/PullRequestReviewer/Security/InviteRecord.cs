// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Metadata describing a reusable collaborator invitation (without exposing its raw secret).</summary>
/// <param name="Id">Short invitation identifier.</param>
/// <param name="Label">Collaborator display label.</param>
/// <param name="CreatedAt">UTC creation timestamp.</param>
/// <param name="ExpiresAt">Optional UTC expiration timestamp; <see langword="null"/> when active until revoked.</param>
/// <param name="AccessCount">Number of times the collaborator has signed in or authenticated with this invite.</param>
/// <param name="LastUsedAt">Optional UTC timestamp of the most recent redemption or API use.</param>
[DebuggerDisplay("InviteRecord: {Id} ({Label}, Uses={AccessCount})")]
public sealed record InviteRecord(
    string Id,
    string Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    int AccessCount,
    DateTimeOffset? LastUsedAt);
