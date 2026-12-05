// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders an open pull request row with a closure-free review trigger button.</summary>
[DebuggerDisplay("PullRequestRowItem: #{PullRequest?.Number}")]
public partial class PullRequestRowItem : ComponentBase
{
    /// <summary>Gets or sets the pull request summary.</summary>
    [Parameter]
    public GitHubPullRequestSummary? PullRequest { get; set; }

    /// <summary>Gets or sets a value indicating whether the trigger button is disabled.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Gets or sets the callback invoked with the pull request number.</summary>
    [Parameter]
    public EventCallback<int> OnReviewRequested { get; set; }

    /// <summary>Invokes <see cref="OnReviewRequested"/> for this pull request.</summary>
    /// <returns>A task representing the callback.</returns>
    private Task HandleTriggerAsync() =>
        PullRequest is { } pr ? OnReviewRequested.InvokeAsync(pr.Number) : Task.CompletedTask;
}
