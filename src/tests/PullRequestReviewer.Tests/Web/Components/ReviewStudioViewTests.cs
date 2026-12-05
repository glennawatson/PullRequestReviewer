// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Components.Shared;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for <see cref="ReviewStudioView"/> and the lists it contains.</summary>
[DebuggerDisplay("ReviewStudioViewTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class ReviewStudioViewTests
{
    /// <summary>Repository the stub GitHub returns.</summary>
    private const string RepositoryName = "reactiveui/ReactiveUI";

    /// <summary>Selector for repository and pull request rows.</summary>
    private const string ListItem = ".list-item";

    /// <summary>Verifies the owner's first visit fetches the repositories, and picking a repository and pull request starts a review that can be stopped.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Owner_PicksPullRequestAndStopsReview(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.App.Cli.AgentGate = gate.Task;
        var cut = harness.Context.Render<ReviewStudioView>(static p => p.Add(static x => x.Requester, ReviewRequester.Owner));

        await cut.WaitForStateAsync(() => cut.Markup.Contains(RepositoryName, StringComparison.Ordinal));
        await cut.ClickButtonAsync("Sync from GitHub");
        await cut.ClickContainingAsync(".chip", "All Owners");
        await cut.ClickContainingAsync(".chip", "reactiveui");
        await cut.ClickContainingAsync(ListItem, RepositoryName);
        await cut.WaitForStateAsync(() => cut.Markup.Contains("Fix scheduler", StringComparison.Ordinal));
        await Assert.That(cut.Markup).Contains("Draft");

        await cut.ClickContainingAsync(ListItem, "#77");
        await cut.Find(".btn-block").ClickAsync(new());
        await cut.WaitForStateAsync(() => cut.FindAll(".run-row .btn-danger").Count > 0);
        await cut.Find(".run-select").ClickAsync(new());
        await cut.ClickButtonAsync("Stop");
        gate.SetResult();

        await cut.WaitForStateAsync(() => cut.FindAll(".run-row .btn-danger").Count == 0);
    }

    /// <summary>Verifies a pasted pull request is recognised and a finished review links to the posted comment.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Owner_PastedTargetReviewLinksToComment(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<ReviewStudioView>(static p => p.Add(static x => x.Requester, ReviewRequester.Owner));

        await cut.Find("#pr-search").InputAsync(new() { Value = $"{RepositoryName}#77" });
        await Assert.That(cut.Markup).Contains("Ready to review");

        await cut.Find(".btn-block").ClickAsync(new());

        await cut.WaitForStateAsync(() => cut.Markup.Contains("Review posted", StringComparison.Ordinal));
    }

    /// <summary>Verifies a collaborator sees only their own runs, no sync button, and a hint to paste a pull request.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Guest_SeesOwnRunsOnly(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<ReviewStudioView>(static p => p.Add(static x => x.Requester, ReviewRequester.Guest("inv-1", "alice")));

        await Assert.That(cut.Markup).Contains("Your runs");
        await Assert.That(cut.Markup).Contains("You can still paste owner/repo#number");
        await Assert.That(cut.Markup.Contains("Sync from GitHub", StringComparison.Ordinal)).IsFalse();
    }
}
