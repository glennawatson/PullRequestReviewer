// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Row displaying a mapped local checkout directory in Admin Mode.</summary>
[DebuggerDisplay("LocalLocationRow: {Location.Target}")]
public partial class LocalLocationRow : ComponentBase
{
    /// <summary>Gets or sets the local folder mapping.</summary>
    [Parameter]
    public required LocalRepoLocation Location { get; set; }

    /// <summary>Gets or sets the callback invoked when removed.</summary>
    [Parameter]
    public EventCallback<LocalRepoLocation> OnRemove { get; set; }

    /// <summary>Invokes <see cref="OnRemove"/> for <see cref="Location"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleRemoveAsync() => OnRemove.InvokeAsync(Location);
}
