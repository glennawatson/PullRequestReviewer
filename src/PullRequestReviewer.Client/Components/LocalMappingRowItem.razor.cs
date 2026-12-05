// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders a local repository disk mapping row without loop closure allocations.</summary>
[DebuggerDisplay("LocalMappingRowItem: {Mapping?.Target}")]
public partial class LocalMappingRowItem : ComponentBase
{
    /// <summary>Gets or sets the local repository mapping.</summary>
    [Parameter]
    public LocalRepositoryMapping? Mapping { get; set; }

    /// <summary>Gets or sets the callback invoked with the target key when removed.</summary>
    [Parameter]
    public EventCallback<string> OnRemove { get; set; }

    /// <summary>Invokes <see cref="OnRemove"/> for <see cref="Mapping"/>.</summary>
    /// <returns>A task representing the callback.</returns>
    private Task HandleRemoveAsync() =>
        Mapping is { } map ? OnRemove.InvokeAsync(map.Target) : Task.CompletedTask;
}
