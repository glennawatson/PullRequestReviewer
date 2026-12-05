// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Returned once at creation time so the local PC owner can share the invite link or bearer secret.</summary>
/// <param name="SecretToken">The raw cryptographic bearer secret (shown only once).</param>
/// <param name="Descriptor">The stored metadata for the invite.</param>
[DebuggerDisplay("MintedInviteToken: {Descriptor.InviteId}")]
public sealed record MintedInviteToken(string SecretToken, InviteTokenDescriptor Descriptor);
