// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="PullRequestReviewDispatcher"/>.</summary>
[DebuggerDisplay("PullRequestReviewDispatcherTests")]
public sealed partial class PullRequestReviewDispatcherTests : IDisposable
{
    /// <summary>Allowed GitHub organisation.</summary>
    private const string AllowedOrg = "reactiveui";

    /// <summary>Allowed repository.</summary>
    private const string AllowedRepo = "ReactiveUI";

    /// <summary>Pull request number used by the tests.</summary>
    private const int PullNumber = 55;

    /// <summary>Per-test settings file.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-disp-{Guid.NewGuid():N}.json");

    /// <summary>Scripted CLIs.</summary>
    private readonly ScriptedGitHubCli _cli = new();

    /// <summary>Audit log shared by the dispatcher under test.</summary>
    private readonly SecurityAuditLog _auditLog = new(TimeProvider.System);

    /// <summary>Entries recorded during the test.</summary>
    private readonly List<AuditEntry> _auditEntries = [];

    /// <summary>Initializes a new instance of the <see cref="PullRequestReviewDispatcherTests"/> class.</summary>
    public PullRequestReviewDispatcherTests() => _ = _auditLog.Entries.Subscribe(_auditEntries.Add);

    /// <summary>Gets a collaborator requester.</summary>
    private static ReviewRequester Alice => ReviewRequester.Guest("inv-alice", "alice");

    /// <summary>Gets the reviewed pull request.</summary>
    private static PullRequestTarget Target => new(AllowedOrg, AllowedRepo, PullNumber);

    /// <inheritdoc />
    public void Dispose()
    {
        _auditLog.Dispose();
        if (File.Exists(_settingsPath))
        {
            File.Delete(_settingsPath);
        }
    }

    /// <summary>
    /// Verifies an owner review checks out the PR, strips agent configuration, runs the agent read-only without the
    /// GitHub token, posts a comment-only review and deletes the checkout.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_AllowedOwner_RunsReadOnlyAgentAndPostsCommentReview(CancellationToken cancellationToken)
    {
        using var store = CreateStore(ReviewerSettings.Default with { AllowGuestPrivateRepositories = false });
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Completed);
        await Assert.That(_cli.AgentSpec).IsNotNull();
        var agent = _cli.AgentSpec!;
        await Assert.That(agent.InheritEnvironment).IsFalse();
        await Assert.That(agent.Environment!.ContainsKey("GH_TOKEN")).IsFalse();
        await Assert.That(agent.Environment!.ContainsKey("GITHUB_TOKEN")).IsFalse();
        await Assert.That(_cli.AgentSawPlantedConfiguration).IsFalse();
        await Assert.That(Directory.Exists(agent.WorkingDirectory!)).IsFalse();
        await Assert.That(_cli.PostArguments!).Contains("event=COMMENT");
        await Assert.That(_cli.PostArguments!).Contains($"commit_id={ScriptedGitHubCli.HeadSha}");
        await Assert.That(_cli.PostedBody!).Contains(_cli.AgentOutput);
        await Assert.That(run.ReviewUrl?.ToString()).IsEqualTo(ScriptedGitHubCli.ReviewUrl);
    }

    /// <summary>
    /// Verifies container mode runs the agent through the container CLI with the checkout mounted read-only, reads the
    /// review from its output, posts it, and force-removes the container afterwards.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_ContainerMode_RunsAgentInHardenedContainerAndRemovesIt(CancellationToken cancellationToken)
    {
        var container = AgentContainerSettings.Default with { Enabled = true, Engine = "podman", Network = "prr-agents" };
        using var store = CreateStore(ReviewerSettings.Default with { Agent = AgentSettings.Default with { Container = container } });
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Completed);
        await Assert.That(_cli.AgentSpec).IsNull();
        var args = _cli.ContainerSpec!.Arguments;
        await Assert.That(args).Contains("--read-only");
        await Assert.That(args).Contains("no-new-privileges");
        await Assert.That(args).Contains("prr-agents");
        await Assert.That(args).Contains("claude");
        await Assert.That(args).Contains("/workspace");
        await Assert.That(_cli.AgentSawPlantedConfiguration).IsFalse();
        await Assert.That(_cli.ContainerSpec.Environment!.ContainsKey("GH_TOKEN")).IsFalse();
        await Assert.That(_cli.RemovedContainers).Contains($"prr-agent-{run.Id}");
        await Assert.That(_cli.PostedBody!).Contains(_cli.AgentOutput);
    }

    /// <summary>Verifies a container review that is cut short still removes its container and posts nothing.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_ContainerReviewCutShort_StillRemovesContainer(CancellationToken cancellationToken)
    {
        _cli.FailStep = "agent-cancel";
        var container = AgentContainerSettings.Default with { Enabled = true, Engine = "podman" };
        using var store = CreateStore(ReviewerSettings.Default with { Agent = AgentSettings.Default with { Container = container } });
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Canceled);
        await Assert.That(_cli.RemovedContainers).Contains($"prr-agent-{run.Id}");
        await Assert.That(_cli.PostedBody).IsNull();
    }

    /// <summary>Verifies a repository outside the allow list is refused and the refusal is audited.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_DisallowedOwner_ThrowsAndAuditsDenial()
    {
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        await Assert.That(() => dispatcher.Dispatch(new("someone-else", "Repo", 1), Alice)).Throws<UnauthorizedAccessException>();
        await Assert.That(_auditEntries.Exists(static e => e.Action == "review.request" && e.Outcome == AuditOutcomes.Denied)).IsTrue();
    }

    /// <summary>Verifies a single repository on the allow list can be reviewed even when its owner is not allowed.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_RepositoryAllowListedAlone_IsReviewed(CancellationToken cancellationToken)
    {
        using var store = CreateStore(ReviewerSettings.Default with { AllowedOwners = [], AllowedRepositories = ["reactiveui/ReactiveUI"] });
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Completed);
        await Assert.That(() => dispatcher.Dispatch(new(AllowedOrg, "Other", 1), ReviewRequester.Owner)).Throws<UnauthorizedAccessException>();
    }

    /// <summary>Verifies a collaborator cannot review a private repository unless the owner allows it, and nothing is posted.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_GuestOnPrivateRepository_FailsWithoutCheckoutOrPost(CancellationToken cancellationToken)
    {
        _cli.RepositoryIsPrivate = true;
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, Alice);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Failed);
        await Assert.That(_cli.AgentSpec).IsNull();
        await Assert.That(_cli.PostedBody).IsNull();
    }

    /// <summary>Verifies a closed pull request is not reviewed.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_ClosedPullRequest_Fails(CancellationToken cancellationToken)
    {
        _cli.PullRequestState = "MERGED";
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Failed);
        await Assert.That(_cli.AgentSpec).IsNull();
    }

    /// <summary>Verifies agent output containing a credential is never posted.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_AgentLeaksToken_FailsWithoutPosting(CancellationToken cancellationToken)
    {
        _cli.AgentOutput = "Found it: ghp_abcdefghijklmnopqrstuvwxyz0123456789";
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target, ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Failed);
        await Assert.That(_cli.PostedBody).IsNull();
    }

    /// <summary>Verifies a collaborator may only have one review at a time, cannot see or cancel another's run, and the owner sees all.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_GuestRuns_AreLimitedAndIsolated(CancellationToken cancellationToken)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cli.AgentGate = gate.Task;
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);
        var bob = ReviewRequester.Guest("inv-bob", "bob");

        var aliceRun = dispatcher.Dispatch(Target, Alice);

        await Assert.That(() => dispatcher.Dispatch(Target, Alice)).Throws<ReviewLimitException>();
        await Assert.That(dispatcher.Cancel(aliceRun.Id, bob)).IsFalse();
        await Assert.That(PullRequestReviewDispatcher.FilterVisibleRuns(dispatcher.CurrentRuns, bob).Count).IsEqualTo(0);
        await Assert.That(PullRequestReviewDispatcher.FilterVisibleRuns(dispatcher.CurrentRuns, Alice).Count).IsEqualTo(1);
        await Assert.That(PullRequestReviewDispatcher.FilterVisibleRuns(dispatcher.CurrentRuns, ReviewRequester.Owner).Count).IsEqualTo(1);

        await Assert.That(dispatcher.Cancel(aliceRun.Id, Alice)).IsTrue();
        await aliceRun.Completion.WaitAsync(cancellationToken);
        await Assert.That(aliceRun.Status).IsEqualTo(ReviewRunStatus.Canceled);
        gate.SetResult();
    }

    /// <summary>Creates a settings store allowing <see cref="AllowedOrg"/> with a fixed token.</summary>
    /// <param name="seed">Base settings.</param>
    /// <returns>Settings store.</returns>
    private ReviewerSettingsStore CreateStore(ReviewerSettings seed)
    {
        var settings = seed with
        {
            AllowedOwners = seed.AllowedRepositories is { Count: > 0 } ? seed.AllowedOwners : [AllowedOrg],
            GitHubToken = "ghs_test",
            Agent = seed.Agent with { Kind = AgentKind.ClaudeCode },
        };

        return new(settings, _settingsPath);
    }

    /// <summary>Creates the dispatcher under test.</summary>
    /// <param name="store">Settings store.</param>
    /// <returns>Dispatcher.</returns>
    private PullRequestReviewDispatcher CreateDispatcher(ReviewerSettingsStore store) =>
        new(store, _cli.CreateRunner(), agents: null, TimeProvider.System, _auditLog);
}
