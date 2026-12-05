// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="ReviewStudioViewModel"/>.</summary>
[DebuggerDisplay("ReviewStudioViewModelTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed partial class ReviewStudioViewModelTests : IDisposable
{
    /// <summary>Pull request number used in shorthand tests.</summary>
    private const int ShorthandPullNumber = 77;

    /// <summary>Allowed GitHub organisation.</summary>
    private const string AllowedOrg = "reactiveui";

    /// <summary>Per-test settings file.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-vm-{Guid.NewGuid():N}.json");

    /// <summary>Scripted CLIs.</summary>
    private readonly ScriptedGitHubCli _cli = new();

    /// <inheritdoc />
    public void Dispose()
    {
        if (File.Exists(_settingsPath))
        {
            File.Delete(_settingsPath);
        }
    }

    /// <summary>Verifies the owner can parse shorthand, start a review, and watch its output stream.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartReviewCommand_OwnerShorthand_DispatchesAndStreamsOutput(CancellationToken cancellationToken)
    {
        await using var services = await CreateServicesAsync();
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Owner;

        vm.SearchQuery = "reactiveui/ReactiveUI#77";
        await Assert.That(vm.CanStartReview).IsTrue();
        PullRequestTarget expected = new(AllowedOrg, "ReactiveUI", ShorthandPullNumber);
        await Assert.That(vm.DirectTarget).IsEqualTo(expected);

        var run = await vm.StartReviewCommand.Execute();
        await run!.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.TriggeredBy).IsEqualTo("owner");
        await Assert.That(vm.LiveLogLines).Contains("agent: reading the diff");
    }

    /// <summary>Verifies a collaborator only sees their own runs and cannot select or cancel the owner's.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Runs_Guest_SeesOnlyOwnRuns(CancellationToken cancellationToken)
    {
        await using var services = await CreateServicesAsync();
        var ownerRun = services.Dispatcher.Dispatch(new(AllowedOrg, "ReactiveUI", 1), ReviewRequester.Owner);
        await ownerRun.Completion.WaitAsync(cancellationToken);

        using var guestVm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        guestVm.Requester = ReviewRequester.Guest("inv-1", "alice");
        using var ownerVm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        ownerVm.Requester = ReviewRequester.Owner;

        _ = await guestVm.SelectRunCommand.Execute(ownerRun);
        var cancelled = await guestVm.CancelReviewCommand.Execute(ownerRun.Id);

        await Assert.That(guestVm.Runs.Count).IsEqualTo(0);
        await Assert.That(guestVm.SelectedRun).IsNull();
        await Assert.That(cancelled).IsFalse();
        await Assert.That(ownerVm.Runs.Count).IsEqualTo(1);
    }

    /// <summary>Verifies collaborators cannot run a full GitHub sync.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncRepositoriesCommand_Guest_CannotExecute()
    {
        await using var services = await CreateServicesAsync();
        using var vm = ReviewStudioViewModel.Create(services.Index, services.Dispatcher, services.Store, services.TunnelHost);
        vm.Requester = ReviewRequester.Guest("inv-1", "alice");

        var canExecute = true;
        using var subscription = vm.SyncRepositoriesCommand.CanExecute.Subscribe(value => canExecute = value);

        await Assert.That(canExecute).IsFalse();
    }

    /// <summary>Builds the services a view model needs, with GitHub answering every request with an empty list.</summary>
    /// <returns>Services.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<StudioServices> CreateServicesAsync() => CreateServicesAsync(static _ => (HttpStatusCode.OK, "[]"), allowGuestPrivate: false);

    /// <summary>Builds the services a view model needs.</summary>
    /// <param name="responder">Answers GitHub API requests.</param>
    /// <param name="allowGuestPrivate">Whether collaborators may see private repositories.</param>
    /// <returns>Services.</returns>
    private Task<StudioServices> CreateServicesAsync(Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> responder, bool allowGuestPrivate)
    {
        var seed = ReviewerSettings.Default with
        {
            AllowedOwners = [AllowedOrg],
            GitHubToken = "tok",
            AllowGuestPrivateRepositories = allowGuestPrivate,
            Agent = AgentSettings.Default with { Kind = AgentKind.Codex },
        };

        var store = new ReviewerSettingsStore(seed, _settingsPath);
        var runner = _cli.CreateRunner();
        var handler = new StubHttpMessageHandler(responder);
        var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
        var index = new RepositoryIndex(api, store, runner);
        var dispatcher = new PullRequestReviewDispatcher(store, runner);
        var tunnelHost = new TunnelHost(store, runner);
        return Task.FromResult(new StudioServices(store, handler, httpClient, index, dispatcher, tunnelHost));
    }

    /// <summary>Services shared by a view model under test.</summary>
    /// <param name="Store">Settings store.</param>
    /// <param name="Handler">HTTP stub.</param>
    /// <param name="HttpClient">HTTP client.</param>
    /// <param name="Index">Repository index.</param>
    /// <param name="Dispatcher">Review dispatcher.</param>
    /// <param name="TunnelHost">Tunnel host.</param>
    private sealed record StudioServices(
        ReviewerSettingsStore Store,
        StubHttpMessageHandler Handler,
        HttpClient HttpClient,
        RepositoryIndex Index,
        PullRequestReviewDispatcher Dispatcher,
        TunnelHost TunnelHost) : IAsyncDisposable
    {
        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await TunnelHost.DisposeAsync();
            Dispatcher.Dispose();
            Index.Dispose();
            HttpClient.Dispose();
            Handler.Dispose();
            Store.Dispose();
        }
    }
}
