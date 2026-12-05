// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using PullRequestReviewer.Agents;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Repository, pull request and run selection tests for <see cref="ReviewStudioViewModel"/>.</summary>
public sealed partial class ReviewStudioViewModelTests
{
    /// <summary>Pull request number GitHub lists as open.</summary>
    private const int OpenPullNumber = 7;

    /// <summary>Pull request number the owner types.</summary>
    private const int TypedPullNumber = 12;

    /// <summary>Repositories GitHub lists.</summary>
    private const int ListedRepositories = 2;

    /// <summary>Most seconds to wait for a condition.</summary>
    private const int WaitSeconds = 5;

    /// <summary>Milliseconds between condition checks.</summary>
    private const int PollMilliseconds = 20;

    /// <summary>Name of the public repository.</summary>
    private const string RepoName = "ReactiveUI";

    /// <summary>Owner reviews started while the signed-in user keeps changing.</summary>
    private const int RaceRuns = 150;

    /// <summary>Lines kept in the live log.</summary>
    private const int MaxVisibleLogLines = 600;

    /// <summary>Gets a collaborator requester.</summary>
    private static ReviewRequester Alice => ReviewRequester.Guest("inv-1", "alice");

    /// <summary>Gets the public repository GitHub returns.</summary>
    private static GitHubRepository PublicRepo => new(RepoName, $"{AllowedOrg}/{RepoName}", new(AllowedOrg), null, IsPrivate: false, null, null, null);

    /// <summary>Verifies picking a repository loads its open pull requests and selects the first, and a typed number or pull request row picks another.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SelectRepository_LoadsPullsAndResolvesTarget()
    {
        await using var services = await CreateServicesAsync(static request => Answer(request.RequestUri!.AbsolutePath), allowGuestPrivate: false);
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Owner;

        await Assert.That(vm.ResolveSelectedTarget()).IsNull();
        var pulls = await vm.SelectRepositoryCommand.Execute(PublicRepo);

        await Assert.That(pulls.Count).IsEqualTo(1);
        await Assert.That(vm.ResolveSelectedTarget()!.PullNumber).IsEqualTo(OpenPullNumber);
        await Assert.That(vm.StatusMessage).StartsWith("Loaded 1 ");

        vm.SelectedPullRequest = null;
        vm.ManualPullNumber = $" {TypedPullNumber} ";
        await Assert.That(vm.ResolveSelectedTarget()!.PullNumber).IsEqualTo(TypedPullNumber);
        await Assert.That(vm.CanStartReview).IsTrue();

        vm.ManualPullNumber = "abc";
        await Assert.That(vm.ResolveSelectedTarget()).IsNull();
        await Assert.That(vm.CanStartReview).IsFalse();

        _ = await vm.SelectPullRequestCommand.Execute(pulls[0]);
        await Assert.That(vm.ManualPullNumber).IsEqualTo($"{OpenPullNumber}");
    }

    /// <summary>Verifies a repository with no open pull requests says so, and a failed load reports an error.</summary>
    /// <param name="repositoryName">Repository to pick.</param>
    /// <param name="isError">Whether the load fails.</param>
    /// <param name="message">Expected status start.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("Empty", false, "No open pull requests")]
    [Arguments("Broken", true, "Failed to load pull requests")]
    public async Task SelectRepository_EmptyOrFailing_ReportsStatus(string repositoryName, bool isError, string message)
    {
        await using var services = await CreateServicesAsync(static request => Answer(request.RequestUri!.AbsolutePath), allowGuestPrivate: false);
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);

        var pulls = await vm.SelectRepositoryCommand.Execute(PublicRepo with { Name = repositoryName, FullName = $"{AllowedOrg}/{repositoryName}" });

        await Assert.That(pulls.Count).IsEqualTo(0);
        await Assert.That(vm.IsError).IsEqualTo(isError);
        await Assert.That(vm.StatusMessage).StartsWith(message);
        await Assert.That(vm.IsBusy).IsFalse();
    }

    /// <summary>Verifies the owner can sync, a failing sync reports an error, and a collaborator only gets the last sync.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncRepositories_OwnerFailureAndGuest(CancellationToken cancellationToken)
    {
        var fail = false;
        await using var services = await CreateServicesAsync(request => fail ? throw new HttpRequestException("offline") : Answer(request.RequestUri!.AbsolutePath), allowGuestPrivate: false);
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Owner;

        var synced = await vm.SyncRepositoriesCommand.Execute();
        await Assert.That(synced.Count).IsEqualTo(ListedRepositories);
        await Assert.That(vm.StatusMessage).IsEqualTo("Indexed 2 allowed repositories.");

        fail = true;
        var afterFailure = await vm.SyncRepositoriesCommand.Execute();
        await Assert.That(afterFailure.Count).IsEqualTo(ListedRepositories);
        await Assert.That(vm.IsError).IsTrue();
        await Assert.That(vm.StatusMessage).StartsWith("GitHub sync failed");

        vm.Requester = Alice;
        await Assert.That((await vm.SyncRepositoriesCommand.Execute()).Count).IsEqualTo(ListedRepositories);
        await WaitUntilAsync(() => vm.MatchingRepositories.Count == 1, cancellationToken);
        await Assert.That(vm.MatchingRepositories[0].IsPrivate).IsFalse();
    }

    /// <summary>Verifies collaborators see private repositories only when the owner allows it, and a blank query still searches.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MatchingRepositories_GuestSeesPrivateWhenAllowed(CancellationToken cancellationToken)
    {
        await using var services = await CreateServicesAsync(static request => Answer(request.RequestUri!.AbsolutePath), allowGuestPrivate: true);
        _ = await services.Index.SyncAsync(cancellationToken);
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = Alice;

        vm.SearchQuery = null!;

        await WaitUntilAsync(() => vm.MatchingRepositories.Count == ListedRepositories, cancellationToken);
        await Assert.That(vm.DirectTarget).IsNull();
    }

    /// <summary>Verifies a collaborator's open page drops private repositories as soon as the owner stops sharing them, without waiting for the next search.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MatchingRepositories_OwnerStopsSharingPrivate_HidesThemAtOnce(CancellationToken cancellationToken)
    {
        await using var services = await CreateServicesAsync(static request => Answer(request.RequestUri!.AbsolutePath), allowGuestPrivate: true);
        _ = await services.Index.SyncAsync(cancellationToken);
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = Alice;
        await WaitUntilAsync(() => vm.MatchingRepositories.Count == ListedRepositories, cancellationToken);

        _ = await services.Store.SaveAsync(services.Store.Current with { AllowGuestPrivateRepositories = false }, cancellationToken);

        await Assert.That(vm.MatchingRepositories.Count).IsEqualTo(1);
        await Assert.That(vm.MatchingRepositories[0].IsPrivate).IsFalse();

        _ = await services.Store.SaveAsync(services.Store.Current with { AllowGuestPrivateRepositories = true }, cancellationToken);

        await Assert.That(vm.MatchingRepositories.Count).IsEqualTo(ListedRepositories);
    }

    /// <summary>Verifies starting a review with no target, or one outside the allow list, reports the reason.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartReview_NoTargetOrRefused_ReportsError()
    {
        await using var services = await CreateServicesAsync();
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Owner;

        var none = await vm.StartReviewCommand.Execute();
        await Assert.That(none).IsNull();
        await Assert.That(vm.StatusMessage).StartsWith("Select an open pull request");

        vm.SearchQuery = "someone/else#3";
        var refused = await vm.StartReviewCommand.Execute();
        await Assert.That(refused).IsNull();
        await Assert.That(vm.IsError).IsTrue();
        await Assert.That(vm.StatusMessage).Contains("not in the allowed");
    }

    /// <summary>Verifies the live log keeps only the newest lines, a run can be picked, and switching to a collaborator drops the owner's run.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Runs_LogCapSelectionAndRequesterSwitch(CancellationToken cancellationToken)
    {
        _cli.ExtraAgentLines = MaxVisibleLogLines;
        await using var services = await CreateServicesAsync();
        var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Owner;
        var first = services.Dispatcher.Dispatch(new(AllowedOrg, RepoName, 1), ReviewRequester.Owner);
        await first.Completion.WaitAsync(cancellationToken);
        var second = services.Dispatcher.Dispatch(new(AllowedOrg, RepoName, ListedRepositories), ReviewRequester.Owner);
        await second.Completion.WaitAsync(cancellationToken);

        _ = await vm.SelectRunCommand.Execute(second);
        await Assert.That(vm.SelectedRun).IsEqualTo(second);
        await Assert.That(vm.LiveLogLines.Count).IsEqualTo(MaxVisibleLogLines);
        await Assert.That(vm.LiveLogLines[^1]).StartsWith("[PullRequestReviewer]");

        vm.Requester = Alice;
        await Assert.That(vm.SelectedRun).IsNull();
        await Assert.That(vm.IsOwner).IsFalse();

        vm.Dispose();
        vm.Dispose();
    }

    /// <summary>
    /// Verifies a collaborator never ends up with another person's run selected when run updates arrive from the
    /// dispatcher while the page switches who is signed in. The fuzz tests found this race.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Requester_SwitchedWhileRunsUpdate_NeverSelectsAnotherPersonsRun(CancellationToken cancellationToken)
    {
        await using var services = await CreateServicesAsync();
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var updates = Task.Run(
            async () =>
            {
                for (var i = 0; i < RaceRuns && !stop.IsCancellationRequested; i++)
                {
                    var run = services.Dispatcher.Dispatch(new(AllowedOrg, RepoName, i + 1), ReviewRequester.Owner);
                    await run.Completion.WaitAsync(stop.Token);
                }
            },
            stop.Token);

        var leaked = 0;
        while (!updates.IsCompleted)
        {
            vm.Requester = ReviewRequester.Owner;
            vm.Requester = Alice;
            leaked += vm.SelectedRun is { } selected && !Alice.CanAccess(selected) ? 1 : 0;
        }

        await updates;
        await Assert.That(leaked).IsEqualTo(0);
    }

    /// <summary>Answers GitHub API requests for the selection tests.</summary>
    /// <param name="path">Request path.</param>
    /// <returns>Status and JSON body.</returns>
    private static (HttpStatusCode Status, string Json) Answer(string path) => path switch
    {
        "/user/repos" => (HttpStatusCode.OK, $"[{RepoJson(RepoName, isPrivate: false)},{RepoJson("Secret", isPrivate: true)}]"),
        "/repos/reactiveui/ReactiveUI/pulls" => (HttpStatusCode.OK, """[{"number":7,"title":"Fix","draft":false,"user":{"login":"dev"},"html_url":"https://github.com/reactiveui/ReactiveUI/pull/7","updated_at":"2026-12-01T00:00:00Z","head":{"ref":"fix","sha":"abc"},"base":{"ref":"main","sha":"def"}}]"""),
        "/repos/reactiveui/Empty/pulls" => (HttpStatusCode.OK, "[]"),
        "/repos/reactiveui/Broken/pulls" => (HttpStatusCode.InternalServerError, """{"message":"boom"}"""),
        _ => (HttpStatusCode.OK, "[]"),
    };

    /// <summary>Builds one repository's JSON.</summary>
    /// <param name="name">Repository name.</param>
    /// <param name="isPrivate">Whether it is private.</param>
    /// <returns>JSON object.</returns>
    private static string RepoJson(string name, bool isPrivate) =>
        $$"""{"name":"{{name}}","full_name":"reactiveui/{{name}}","owner":{"login":"reactiveui"},"private":{{(isPrivate ? "true" : "false")}}}""";

    /// <summary>Waits until <paramref name="condition"/> holds, checking often for a few seconds.</summary>
    /// <param name="condition">Condition to wait for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(WaitSeconds));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
        while (!condition())
        {
            _ = await timer.WaitForNextTickAsync(timeout.Token);
        }
    }
}
