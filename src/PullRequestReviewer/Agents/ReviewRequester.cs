// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Agents;

/// <summary>Who asked for a review.</summary>
/// <param name="Id">Stable identity used for limits and ownership: <c>owner</c>, or the collaborator invite ID.</param>
/// <param name="Label">Display name shown in the UI and the posted review.</param>
/// <param name="IsOwner">Whether this is the machine owner rather than an invited collaborator.</param>
[DebuggerDisplay("ReviewRequester: {Label} (Owner={IsOwner})")]
public sealed record ReviewRequester(string Id, string Label, bool IsOwner)
{
    /// <summary>Gets the machine owner.</summary>
    public static ReviewRequester Owner { get; } = new("owner", "owner", IsOwner: true);

    /// <summary>Creates a collaborator requester for an invite.</summary>
    /// <param name="inviteId">Invite ID.</param>
    /// <param name="label">Invite label.</param>
    /// <returns>Collaborator requester.</returns>
    public static ReviewRequester Guest(string inviteId, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);
        return new($"invite:{inviteId}", string.IsNullOrWhiteSpace(label) ? "collaborator" : label.Trim(), IsOwner: false);
    }

    /// <summary>Checks whether this requester may see or cancel <paramref name="run"/>.</summary>
    /// <param name="run">Review run.</param>
    /// <returns><see langword="true"/> for the owner or the collaborator who started the run.</returns>
    public bool CanAccess(ReviewRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return IsOwner || string.Equals(run.RequesterId, Id, StringComparison.Ordinal);
    }
}
