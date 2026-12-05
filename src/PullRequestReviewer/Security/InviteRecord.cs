// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Metadata describing a minted guest invitation (without exposing its raw secret).</summary>
/// <param name="Id">Short invitation identifier.</param>
/// <param name="Label">Friendly guest label.</param>
/// <param name="ExpiresAt">UTC expiration timestamp.</param>
/// <param name="Redeemed">Whether the single-use invitation has been redeemed.</param>
[DebuggerDisplay("InviteRecord: {Id} ({Label}, Redeemed={Redeemed})")]
public sealed record InviteRecord(
    string Id,
    string Label,
    DateTimeOffset ExpiresAt,
    bool Redeemed);
