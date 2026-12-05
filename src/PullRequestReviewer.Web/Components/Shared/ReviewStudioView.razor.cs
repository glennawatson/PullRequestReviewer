// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Agents;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Reactive Blazor component for the main Pull Request Review Studio.</summary>
[DebuggerDisplay("ReviewStudioView: Caller={CallerLabel}")]
public partial class ReviewStudioView : ReactiveInjectableComponentBase<ReviewStudioViewModel>
{
    /// <summary>Tracks whether the initial background repository sync has been triggered.</summary>
    private bool _initialSyncTriggered;

    /// <summary>Gets or sets the authenticated caller label.</summary>
    [Parameter]
    public string CallerLabel { get; set; } = "owner";

    /// <summary>Gets or sets a value indicating whether the caller is the direct localhost owner.</summary>
    [Parameter]
    public bool IsLocalOwner { get; set; } = true;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (ViewModel is not null)
        {
            ViewModel.CallerLabel = CallerLabel;
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (!firstRender
            || _initialSyncTriggered
            || ViewModel is not { MatchingRepositories.Count: 0, AllowedOwners.Count: > 0 })
        {
            return;
        }

        _initialSyncTriggered = true;
        _ = await ViewModel.SyncRepositoriesCommand.Execute();
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SyncRepositoriesCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnSyncClickedAsync()
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SyncRepositoriesCommand.Execute();
        }
    }

    /// <summary>Updates the active owner chip filter.</summary>
    /// <param name="owner">Selected owner or <see langword="null"/>.</param>
    private void OnOwnerSelected(string? owner)
    {
        if (ViewModel is not null)
        {
            ViewModel.SelectedOwner = owner;
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectRepositoryCommand"/>.</summary>
    /// <param name="repository">Selected repository.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRepositorySelectedAsync(GitHubRepository repository)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectRepositoryCommand.Execute(repository);
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectPullRequestCommand"/>.</summary>
    /// <param name="pullRequest">Selected pull request.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnPullRequestSelectedAsync(GitHubPullRequest pullRequest)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectPullRequestCommand.Execute(pullRequest);
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.StartReviewCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnStartReviewClickedAsync()
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.StartReviewCommand.Execute();
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectRunCommand"/>.</summary>
    /// <param name="run">Selected review run.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRunSelectedAsync(ReviewRun run)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectRunCommand.Execute(run);
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.CancelReviewCommand"/>.</summary>
    /// <param name="runId">Run identifier to cancel.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnCancelRunAsync(string runId)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.CancelReviewCommand.Execute(runId);
        }
    }
}
