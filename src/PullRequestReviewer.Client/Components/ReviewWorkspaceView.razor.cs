// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Client.ViewModels;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using ReactiveUI.Blazor;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders the fast repository typeahead bar, open PR drawer and 5-stage verified review inspector.</summary>
[DebuggerDisplay("ReviewWorkspaceView: SelectedRepo={ViewModel?.SelectedRepository?.FullName}")]
public partial class ReviewWorkspaceView : ReactiveComponentBase<ReviewWorkspaceViewModel>
{
    /// <summary>Ordered visual pipeline steps displayed in the review stepper.</summary>
    private static readonly (int Order, ReviewStage Stage, string Label)[] PipelineSteps =
    [
        (1, ReviewStage.Validating, "Validate & Fetch Diff"),
        (2, ReviewStage.PreparingScratch, "Scratch Dependencies"),
        (3, ReviewStage.DraftingReview, "AI Review Pass"),
        (4, ReviewStage.VerifyingReview, "Verify Claims"),
        (5, ReviewStage.PublishingReview, "Publish to GitHub"),
    ];

    /// <summary>Gets or sets the current authentication status so owner filter pills can be displayed.</summary>
    [Parameter]
    public AuthStatusResponse? AuthStatus { get; set; }

    /// <summary>Gets or sets a value indicating whether the caller has Owner privileges.</summary>
    [Parameter]
    public bool IsOwner { get; set; }

    /// <summary>Formats <paramref name="stage"/> into concise UI text.</summary>
    /// <param name="stage">Pipeline stage.</param>
    /// <returns>Display label.</returns>
    private static string FormatStage(ReviewStage stage) => stage switch
    {
        ReviewStage.Queued => "Queued",
        ReviewStage.Validating => "Validating",
        ReviewStage.PreparingScratch => "Scratch Prep",
        ReviewStage.DraftingReview => "Reviewing",
        ReviewStage.VerifyingReview => "Verifying",
        ReviewStage.AwaitingApproval => "Needs Approval",
        ReviewStage.PublishingReview => "Publishing",
        ReviewStage.Completed => "Published",
        ReviewStage.Failed => "Failed",
        ReviewStage.Canceled => "Cancelled",
        _ => stage.ToString(),
    };

    /// <summary>Returns the CSS modifier class for <paramref name="stage"/>.</summary>
    /// <param name="stage">Pipeline stage.</param>
    /// <returns>CSS class name.</returns>
    private static string GetStageClass(ReviewStage stage) => stage switch
    {
        ReviewStage.Completed => "done",
        ReviewStage.Failed or ReviewStage.Canceled => "fail",
        ReviewStage.AwaitingApproval => "hold",
        _ => "run",
    };

    /// <summary>Returns the CSS modifier class for <paramref name="verdict"/>.</summary>
    /// <param name="verdict">Review verdict.</param>
    /// <returns>CSS class name.</returns>
    private static string GetVerdictClass(ReviewVerdict verdict) => verdict switch
    {
        ReviewVerdict.Approve => "approve",
        ReviewVerdict.RequestChanges => "changes",
        _ => "comment",
    };

    /// <summary>Computes the visual stepper node class comparing <paramref name="current"/> against <paramref name="step"/>.</summary>
    /// <param name="current">Current job stage.</param>
    /// <param name="step">Stepper node stage.</param>
    /// <returns>CSS state class.</returns>
    private static string GetStepStateClass(ReviewStage current, ReviewStage step)
    {
        if (current == ReviewStage.Completed)
        {
            return "step-done";
        }

        if (current is ReviewStage.Failed or ReviewStage.Canceled)
        {
            return "step-fail";
        }

        if ((int)current > (int)step)
        {
            return "step-done";
        }

        return current == step ? "step-active" : "step-pending";
    }

    /// <summary>Updates the typeahead query as the user types.</summary>
    /// <param name="args">Change event arguments.</param>
    private void OnSearchInput(ChangeEventArgs args)
    {
        if (ViewModel is { } vm)
        {
            vm.SearchQuery = args.Value?.ToString() ?? string.Empty;
        }
    }

    /// <summary>Clears the typeahead input.</summary>
    private void ClearSearch()
    {
        if (ViewModel is { } vm)
        {
            vm.SearchQuery = string.Empty;
        }
    }

    /// <summary>Handles keyboard navigation inside the repository search input.</summary>
    /// <param name="args">Keyboard event arguments.</param>
    /// <returns>A task representing any triggered selection.</returns>
    private async Task OnSearchKeyDownAsync(KeyboardEventArgs args)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (string.Equals(args.Key, "ArrowDown", StringComparison.Ordinal))
        {
            vm.MoveHighlight(1);
        }
        else if (string.Equals(args.Key, "ArrowUp", StringComparison.Ordinal))
        {
            vm.MoveHighlight(-1);
        }
        else if (string.Equals(args.Key, "Enter", StringComparison.Ordinal))
        {
            await vm.ConfirmHighlightedAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>Sets the active owner filter.</summary>
    /// <param name="owner">Owner login or <see langword="null"/>.</param>
    /// <returns>A task representing the search refresh.</returns>
    private Task SetOwnerFilterAsync(string? owner) =>
        ViewModel is { } vm ? vm.SetOwnerFilterAsync(owner, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Synchronizes the repository catalog.</summary>
    /// <returns>A task representing the sync.</returns>
    private Task SyncCatalogAsync() =>
        ViewModel is { } vm ? vm.SyncCatalogAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Selects a repository tile.</summary>
    /// <param name="repo">Chosen repository.</param>
    /// <returns>A task representing the PR load.</returns>
    private Task SelectRepositoryAsync(RepositoryEntry repo) =>
        ViewModel is { } vm ? vm.SelectRepositoryAsync(repo, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Reloads open pull requests.</summary>
    /// <returns>A task representing the reload.</returns>
    private Task ReloadPullsAsync() =>
        ViewModel is { } vm ? vm.LoadOpenPullRequestsAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Enqueues a review for the specified pull request.</summary>
    /// <param name="owner">Owner login.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="pullNumber">Pull request number.</param>
    /// <returns>A task representing the enqueue.</returns>
    private Task TriggerReviewAsync(string owner, string repo, int pullNumber) =>
        ViewModel is { } vm ? vm.TriggerReviewAsync(owner, repo, pullNumber, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Enqueues a review for <paramref name="pullNumber"/> within the currently selected repository.</summary>
    /// <param name="pullNumber">Pull request number.</param>
    /// <returns>A task representing the enqueue.</returns>
    private Task TriggerSelectedRepoPrAsync(int pullNumber) =>
        ViewModel is { SelectedRepository: { } repo } vm
            ? vm.TriggerReviewAsync(repo.Owner, repo.Name, pullNumber, CancellationToken.None)
            : Task.CompletedTask;

    /// <summary>Enqueues a review using the manual pull request number box.</summary>
    /// <returns>A task representing the enqueue.</returns>
    private Task TriggerManualPrAsync() =>
        ViewModel is { SelectedRepository: { } repo, ManualPullRequestNumber: > 0 } vm
            ? vm.TriggerReviewAsync(repo.Owner, repo.Name, vm.ManualPullRequestNumber.Value, CancellationToken.None)
            : Task.CompletedTask;

    /// <summary>Selects a job from the history rail.</summary>
    /// <param name="jobId">Job identifier.</param>
    /// <returns>A task representing the load.</returns>
    private Task InspectJobAsync(string jobId) =>
        ViewModel is { } vm ? vm.InspectJobAsync(jobId, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Approves and publishes a held review.</summary>
    /// <returns>A task representing the approval.</returns>
    private Task ApproveJobAsync() =>
        ViewModel is { } vm ? vm.ApproveSelectedJobAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Cancels the active review job.</summary>
    /// <returns>A task representing the cancellation.</returns>
    private Task CancelJobAsync() =>
        ViewModel is { } vm ? vm.CancelSelectedJobAsync(CancellationToken.None) : Task.CompletedTask;
}
