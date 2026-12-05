// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>A signed-in collaborator.</summary>
/// <param name="InviteId">Invite the session was redeemed from.</param>
/// <param name="Label">Invite label.</param>
/// <param name="SessionHash">SHA-256 of the session cookie, used to re-check the session while a Blazor circuit stays open.</param>
[DebuggerDisplay("GuestSession: {Label} (Invite={InviteId})")]
public sealed record GuestSession(string InviteId, string Label, string SessionHash);
