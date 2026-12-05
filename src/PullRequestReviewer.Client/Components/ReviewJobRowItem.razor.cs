// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Review;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders a single review job card in the history rail without loop closure allocations.</summary>
[DebuggerDisplay("ReviewJobRowItem: {Job?.JobId}")]
public partial class ReviewJobRowItem : ComponentBase
{
    /// <summary>Gets or sets the review job summary.</summary>
    [Parameter]
    public ReviewJobSummary? Job { get; set; }

    /// <summary>Gets or sets a value indicating whether this job is currently inspected.</summary>
    [Parameter]
    public bool IsSelected { get; set; }

    /// <summary>Gets or sets the formatted stage label.</summary>
    [Parameter]
    public string StageLabel { get; set; } = string.Empty;

    /// <summary>Gets or sets the stage CSS modifier class.</summary>
    [Parameter]
    public string StageClass { get; set; } = string.Empty;

    /// <summary>Gets or sets the formatted verdict label, when present.</summary>
    [Parameter]
    public string? VerdictLabel { get; set; }

    /// <summary>Gets or sets the verdict CSS modifier class.</summary>
    [Parameter]
    public string VerdictClass { get; set; } = string.Empty;

    /// <summary>Gets or sets the callback invoked with the job identifier.</summary>
    [Parameter]
    public EventCallback<string> OnInspect { get; set; }

    /// <summary>Invokes <see cref="OnInspect"/> for this job.</summary>
    /// <returns>A task representing the callback.</returns>
    private Task HandleInspectAsync() =>
        Job is { } job ? OnInspect.InvokeAsync(job.JobId) : Task.CompletedTask;
}
