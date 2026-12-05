// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Catalog;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders a selectable repository search result tile without loop closure allocations.</summary>
[DebuggerDisplay("RepositoryTileItem: {Repository?.FullName}")]
public partial class RepositoryTileItem : ComponentBase
{
    /// <summary>Gets or sets the repository entry displayed in this tile.</summary>
    [Parameter]
    public RepositoryEntry? Repository { get; set; }

    /// <summary>Gets or sets a value indicating whether this tile is the active repository.</summary>
    [Parameter]
    public bool IsSelected { get; set; }

    /// <summary>Gets or sets a value indicating whether this tile has keyboard highlight focus.</summary>
    [Parameter]
    public bool IsHighlighted { get; set; }

    /// <summary>Gets or sets the callback invoked when this repository is chosen.</summary>
    [Parameter]
    public EventCallback<RepositoryEntry> OnSelected { get; set; }

    /// <summary>Invokes <see cref="OnSelected"/> with <see cref="Repository"/>.</summary>
    /// <returns>A task representing the callback.</returns>
    private Task HandleSelectAsync() =>
        Repository is { } repo ? OnSelected.InvokeAsync(repo) : Task.CompletedTask;
}
