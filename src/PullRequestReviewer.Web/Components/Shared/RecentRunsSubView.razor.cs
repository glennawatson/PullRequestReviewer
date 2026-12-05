// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view displaying recent review runs and stop buttons.</summary>
[DebuggerDisplay("RecentRunsSubView")]
public partial class RecentRunsSubView : ReactiveComponentBase<ReviewStudioViewModel>
{
    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectRunCommand"/>.</summary>
    /// <param name="run">Selected review run.</param>
    /// <returns>A task representing command execution.</returns>
    protected async Task SelectRunAsync(ReviewRun run)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectRunCommand.Execute(run);
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.CancelReviewCommand"/>.</summary>
    /// <param name="runId">Run ID to cancel.</param>
    /// <returns>A task representing command execution.</returns>
    protected async Task CancelRunAsync(string runId)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.CancelReviewCommand.Execute(runId);
        }
    }
}
