// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Agents;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Row displaying a queued, active, or completed <see cref="ReviewRun"/>.</summary>
[DebuggerDisplay("ReviewRunRow: {Run.Id}")]
public partial class ReviewRunRow : ComponentBase
{
    /// <summary>Gets or sets the review run represented by this row.</summary>
    [Parameter]
    public required ReviewRun Run { get; set; }

    /// <summary>Gets or sets a value indicating whether this run is selected.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>Gets or sets the callback invoked to view this run's logs.</summary>
    [Parameter]
    public EventCallback<ReviewRun> OnSelect { get; set; }

    /// <summary>Gets or sets the callback invoked to cancel this run.</summary>
    [Parameter]
    public EventCallback<string> OnCancel { get; set; }

    /// <summary>Gets the CSS badge modifier class for <see cref="ReviewRun.Status"/>.</summary>
    protected string BadgeClass =>
        Run.Status switch
        {
            ReviewRunStatus.Completed => "badge-live",
            ReviewRunStatus.Running => "badge-warn",
            ReviewRunStatus.Failed => "badge-error",
            _ => string.Empty,
        };

    /// <summary>Invokes <see cref="OnSelect"/> for <see cref="Run"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleSelectAsync() => OnSelect.InvokeAsync(Run);

    /// <summary>Invokes <see cref="OnCancel"/> for <see cref="ReviewRun.Id"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleCancelAsync() => OnCancel.InvokeAsync(Run.Id);
}
