// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Describes a minted guest invite token without exposing its raw secret.</summary>
/// <param name="InviteId">The public identifier used to list or revoke the invite.</param>
/// <param name="Label">A human-readable label for who the invite was created for.</param>
/// <param name="CreatedAt">When the invite was created.</param>
/// <param name="ExpiresAt">When the invite expires.</param>
/// <param name="MaxUses">The maximum number of session exchanges or direct API uses allowed.</param>
/// <param name="UsesCount">How many times the invite has been used.</param>
/// <param name="ScopedRepository">An optional <c>owner/repo</c> restriction; when set, the guest can only review that repository.</param>
/// <param name="IsRevoked">Whether the owner has revoked the invite.</param>
[DebuggerDisplay("InviteTokenDescriptor: {InviteId} ({Label})")]
public sealed record InviteTokenDescriptor(
    string InviteId,
    string Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    int MaxUses,
    int UsesCount,
    string? ScopedRepository,
    bool IsRevoked);
