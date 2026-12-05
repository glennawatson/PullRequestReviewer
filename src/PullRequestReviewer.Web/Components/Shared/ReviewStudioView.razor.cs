// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Reactive Blazor component for the main Pull Request Review Studio.</summary>
[DebuggerDisplay("ReviewStudioView: Caller={CallerLabel}")]
public partial class ReviewStudioView : ReactiveInjectableComponentBase<ReviewStudioViewModel>
{
    /// <summary>Default placeholder text shown in the live terminal before a run starts.</summary>
    private const string DefaultTerminalHint =
        "Select a pull request and click 'Review Pull Request Now'. The coding agent checks out the PR into a temp folder, "
        + "runs any dev tools it needs, posts its review with gh pr review, and cleans up.";

    /// <summary>Tracks whether the initial background repository sync has been triggered.</summary>
    private bool _initialSyncTriggered;

    /// <summary>Gets or sets the authenticated caller label.</summary>
    [Parameter]
    public string CallerLabel { get; set; } = "owner";

    /// <summary>Gets or sets a value indicating whether the caller is the direct localhost owner.</summary>
    [Parameter]
    public bool IsLocalOwner { get; set; } = true;

    /// <summary>Gets the terminal output text or default instructions.</summary>
    protected string TerminalText =>
        ViewModel is { LiveLogLines.Count: > 0 }
            ? string.Join('\n', ViewModel.LiveLogLines)
            : DefaultTerminalHint;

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
    protected async Task OnSyncClickedAsync()
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SyncRepositoriesCommand.Execute();
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectRepositoryCommand"/>.</summary>
    /// <param name="repository">Selected repository.</param>
    /// <returns>A task representing command execution.</returns>
    protected async Task OnRepositorySelectedAsync(GitHubRepository repository)
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.SelectRepositoryCommand.Execute(repository);
        }
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.StartReviewCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    protected async Task OnStartReviewClickedAsync()
    {
        if (ViewModel is not null)
        {
            _ = await ViewModel.StartReviewCommand.Execute();
        }
    }
}
