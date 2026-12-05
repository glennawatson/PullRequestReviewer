// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view displaying open pull requests and manual PR input for the selected repository.</summary>
[DebuggerDisplay("SelectedRepositoryPullsSubView")]
public partial class SelectedRepositoryPullsSubView : ReactiveComponentBase<ReviewStudioViewModel>
{
    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectPullRequestCommand"/>.</summary>
    /// <param name="pullRequest">Selected pull request.</param>
    /// <returns>A task representing command execution.</returns>
    protected async Task SelectPullRequestAsync(GitHubPullRequest pullRequest)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectPullRequestCommand.Execute(pullRequest);
        }
    }
}
