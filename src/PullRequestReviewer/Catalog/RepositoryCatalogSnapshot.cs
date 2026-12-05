// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Catalog;

/// <summary>Represents the immutable state of the indexed repository catalog.</summary>
/// <param name="Repositories">The allowed, non-archived repositories currently cached.</param>
/// <param name="IsSyncing">Whether a background GitHub sync is currently running.</param>
/// <param name="LastSyncedAt">When the catalog last finished synchronizing.</param>
/// <param name="LastError">The most recent synchronization warning or error, if any.</param>
[DebuggerDisplay("RepositoryCatalogSnapshot: Count={Repositories.Count}, IsSyncing={IsSyncing}")]
public sealed record RepositoryCatalogSnapshot(
    IReadOnlyList<RepositoryEntry> Repositories,
    bool IsSyncing,
    DateTimeOffset? LastSyncedAt,
    string? LastError)
{
    /// <summary>Gets the initial empty snapshot before the first sync completes.</summary>
    public static RepositoryCatalogSnapshot Empty { get; } = new([], false, null, null);
}
