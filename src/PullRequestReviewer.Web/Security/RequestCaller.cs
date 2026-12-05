// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Web.Security;

/// <summary>Describes the caller identity resolved for an incoming HTTP request.</summary>
/// <param name="IsLocalOwner"><see langword="true"/> when the request arrived on the owner listener with a loopback <c>Host</c>.</param>
/// <param name="IsAuthenticated"><see langword="true"/> for the owner or a collaborator holding a live session cookie.</param>
/// <param name="Label">Display label (<c>owner</c> or the invite label).</param>
/// <param name="InviteId">Invite the collaborator session came from.</param>
/// <param name="SessionHash">SHA-256 hash of the collaborator session cookie, used to end open circuits on revocation.</param>
[DebuggerDisplay("RequestCaller: Label={Label}, Owner={IsLocalOwner}, Auth={IsAuthenticated}")]
public sealed record RequestCaller(bool IsLocalOwner, bool IsAuthenticated, string Label, string? InviteId, string? SessionHash)
{
    /// <summary>Gets the machine owner.</summary>
    public static RequestCaller Owner { get; } = new(IsLocalOwner: true, IsAuthenticated: true, "owner", InviteId: null, SessionHash: null);

    /// <summary>Gets an unauthenticated caller.</summary>
    public static RequestCaller Anonymous { get; } = new(IsLocalOwner: false, IsAuthenticated: false, "anonymous", InviteId: null, SessionHash: null);
}
