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
[DebuggerDisplay("ReviewStudioView: {Requester}")]
public partial class ReviewStudioView : ReactiveInjectableComponentBase<ReviewStudioViewModel>
{
    /// <summary>Default placeholder text shown in the live output before a run starts.</summary>
    private const string DefaultTerminalHint =
        "Pick a pull request and start a review. The app checks it out into a temporary folder, the coding agent reads it "
        + "with read-only tools, and the app posts the agent's review as a comment. The folder is deleted afterwards.";

    /// <summary>Gets or sets the signed-in user.</summary>
    [Parameter]
    [EditorRequired]
    public required ReviewRequester Requester { get; set; }

    /// <summary>Gets a value indicating whether the owner is signed in.</summary>
    protected bool IsLocalOwner => Requester.IsOwner;

    /// <summary>Gets the terminal output text or default instructions.</summary>
    protected string TerminalText =>
        ViewModel!.LiveLogLines.Count > 0
            ? string.Join('\n', ViewModel.LiveLogLines)
            : DefaultTerminalHint;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();

        // The view model is injected before the first parameters are set, so it is never null here or in the handlers below.
        ViewModel!.Requester = Requester;
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);

        // The first render happens once per page, so the list is fetched at most once.
        if (!firstRender || !Requester.IsOwner || ViewModel!.MatchingRepositories.Count != 0 || ViewModel.AllowedOwners.Count == 0)
        {
            return;
        }

        _ = await ViewModel.SyncRepositoriesCommand.Execute();
    }

    /// <summary>Executes <see cref="ReviewStudioViewModel.SyncRepositoriesCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    protected async Task OnSyncClickedAsync() => _ = await ViewModel!.SyncRepositoriesCommand.Execute();

    /// <summary>Executes <see cref="ReviewStudioViewModel.SelectRepositoryCommand"/>.</summary>
    /// <param name="repository">Selected repository.</param>
    /// <returns>A task representing command execution.</returns>
    protected async Task OnRepositorySelectedAsync(GitHubRepository repository) => _ = await ViewModel!.SelectRepositoryCommand.Execute(repository);

    /// <summary>Executes <see cref="ReviewStudioViewModel.StartReviewCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    protected async Task OnStartReviewClickedAsync() => _ = await ViewModel!.StartReviewCommand.Execute();
}
