// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Represents an authenticated guest session established from a valid invite token.</summary>
/// <param name="SessionId">The internal session identifier.</param>
/// <param name="OriginInviteId">The originating invite public identifier.</param>
/// <param name="Label">The invite label.</param>
/// <param name="ExpiresAt">When the session expires.</param>
/// <param name="ScopedRepository">Optional <c>owner/repo</c> scope limit.</param>
[DebuggerDisplay("GuestSessionPrincipal: {Label} (Invite={OriginInviteId})")]
public sealed record GuestSessionPrincipal(
    string SessionId,
    string OriginInviteId,
    string Label,
    DateTimeOffset ExpiresAt,
    string? ScopedRepository);
