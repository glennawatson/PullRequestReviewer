// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Failure, limit and lifetime tests for <see cref="PullRequestReviewDispatcher"/>.</summary>
public sealed partial class PullRequestReviewDispatcherTests
{
    /// <summary>Most finished runs the dispatcher keeps.</summary>
    private const int MaxRetainedFinishedRuns = 50;

    /// <summary>Most reviews one collaborator may request in a day.</summary>
    private const int MaxRunsPerGuestPerWindow = 20;

    /// <summary>Most collaborator reviews that may be active at once.</summary>
    private const int MaxActiveGuestRuns = 6;

    /// <summary>Times to try the dispose race, enough to hit it reliably before the fix.</summary>
    private const int DisposeRaceAttempts = 50;

    /// <summary>Longest a queued run may take to end once the dispatcher is disposed.</summary>
    private static readonly TimeSpan QueuedRunSettleTime = TimeSpan.FromSeconds(5);

    /// <summary>Verifies a missing pull request, a crashing agent and a rejected post each fail the run with the reason, and an agent cut short is reported as timed out.</summary>
    /// <param name="step">Step that fails.</param>
    /// <param name="status">Expected run status.</param>
    /// <param name="message">Expected text in the run output.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("pr view", ReviewRunStatus.Failed, "Could not find pull request")]
    [Arguments("agent", ReviewRunStatus.Failed, "exited with code 2: agent crashed")]
    [Arguments("post", ReviewRunStatus.Failed, "GitHub rejected the review: rejected")]
    [Arguments("agent-cancel", ReviewRunStatus.Canceled, "Review timed out.")]
    public async Task Dispatch_FailingStep_EndsRunWithReason(string step, ReviewRunStatus status, string message, CancellationToken cancellationToken)
    {
        _cli.FailStep = step;
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target);
        await run.Completion.WaitAsync(cancellationToken);
        var lines = new List<string>();
        using var subscription = run.OutputLines.Subscribe(lines.Add);

        await Assert.That(run.Status).IsEqualTo(status);
        await Assert.That(lines.Exists(line => line.Contains(message, StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.TriggeredBy).IsEqualTo("owner");
    }

    /// <summary>Verifies the answer file is posted when it has text, standard output is used when it is blank, and a link that is not https is not shown.</summary>
    /// <param name="fileText">Text the agent writes to its answer file.</param>
    /// <param name="expected">Text expected in the posted body.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("From the answer file.", "From the answer file.")]
    [Arguments("  ", "Looks good.")]
    public async Task Dispatch_AnswerFile_PostsFileTextUnlessBlank(string fileText, string expected, CancellationToken cancellationToken)
    {
        _cli.AgentFileOutput = fileText;
        _cli.PostedLink = "http://github.com/review";
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);

        var run = dispatcher.Dispatch(Target);
        await run.Completion.WaitAsync(cancellationToken);

        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Completed);
        await Assert.That(_cli.PostedBody!).Contains(expected);
        await Assert.That(run.ReviewUrl).IsNull();
    }

    /// <summary>Verifies an agent kind with no registered provider is refused and reported as not installed, and container mode checks the container CLI.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_UnregisteredAgent_IsRefused()
    {
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = new PullRequestReviewDispatcher(store, _cli.CreateRunner(), [new CodexAgent()], TimeProvider.System, _auditLog);
        var container = AgentSettings.Default with { Container = AgentContainerSettings.Default with { Enabled = true, Engine = "prr-no-such-engine" } };

        await Assert.That(() => dispatcher.Dispatch(Target)).Throws<InvalidOperationException>();
        await Assert.That(dispatcher.IsAgentInstalled(AgentKind.ClaudeCode, AgentSettings.Default)).IsFalse();
        await Assert.That(dispatcher.IsAgentInstalled(AgentKind.Codex, container)).IsFalse();
    }

    /// <summary>Verifies the reviewer refuses a collaborator when too many collaborator reviews are already running.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_TooManyGuestRuns_IsBusy(CancellationToken cancellationToken)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cli.AgentGate = gate.Task;
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);
        var runs = new List<ReviewRun>();
        for (var i = 0; i < MaxActiveGuestRuns; i++)
        {
            runs.Add(dispatcher.Dispatch(Target, ReviewRequester.Guest($"inv-{i}", $"guest {i}")));
        }

        await Assert.That(() => dispatcher.Dispatch(Target, Alice)).Throws<ReviewLimitException>().WithMessageContaining("busy");

        gate.SetResult();
        foreach (var run in runs)
        {
            await run.Completion.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Verifies a collaborator is stopped after the daily number of reviews.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_GuestDailyLimit_IsEnforced(CancellationToken cancellationToken)
    {
        using var store = CreateStore(ReviewerSettings.Default with { AllowGuestPrivateRepositories = true });
        using var dispatcher = CreateDispatcher(store);
        for (var i = 0; i < MaxRunsPerGuestPerWindow; i++)
        {
            await dispatcher.Dispatch(Target, Alice).Completion.WaitAsync(cancellationToken);
        }

        await Assert.That(() => dispatcher.Dispatch(Target, Alice)).Throws<ReviewLimitException>().WithMessageContaining("today");
    }

    /// <summary>Verifies only the newest finished runs are kept.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_ManyFinishedRuns_KeepsNewest(CancellationToken cancellationToken)
    {
        using var store = CreateStore(ReviewerSettings.Default);
        using var dispatcher = CreateDispatcher(store);
        ReviewRun? first = null;
        for (var i = 0; i <= MaxRetainedFinishedRuns; i++)
        {
            var run = dispatcher.Dispatch(Target);
            first ??= run;
            await run.Completion.WaitAsync(cancellationToken);
        }

        await Assert.That(dispatcher.CurrentRuns.Count).IsEqualTo(MaxRetainedFinishedRuns);
        await Assert.That(dispatcher.Cancel(first!.Id, ReviewRequester.Owner)).IsFalse();
    }

    /// <summary>Verifies disposing during a run stops publishing, a second dispose is safe, and new reviews are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispose_DuringRun_StopsPublishing()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cli.AgentGate = gate.Task;
        using var store = CreateStore(ReviewerSettings.Default);
        var dispatcher = CreateDispatcher(store);
        var run = dispatcher.Dispatch(Target);

        dispatcher.Dispose();
        dispatcher.Dispose();
        gate.SetResult();
        await run.Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        await Assert.That(run.Completion.IsCompletedSuccessfully).IsTrue();
        await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Canceled);
        await Assert.That(() => dispatcher.Dispatch(Target)).Throws<ObjectDisposedException>();
        await Assert.That(() => dispatcher.Cancel(run.Id, ReviewRequester.Owner)).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies disposing while runs are in flight, with more runs than slots, still lets every run finish. The race only
    /// shows up some of the time, so it is tried many times; the fuzz tests found it.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispose_WhileRunsAreInFlight_FinishesEveryRun(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < DisposeRaceAttempts; attempt++)
        {
            using var store = CreateStore(ReviewerSettings.Default);
            var dispatcher = CreateDispatcher(store);
            var runs = new[] { dispatcher.Dispatch(Target), dispatcher.Dispatch(Target, Alice), dispatcher.Dispatch(Target), dispatcher.Dispatch(Target) };

            dispatcher.Dispose();

            foreach (var run in runs)
            {
                await run.Completion.WaitAsync(QueuedRunSettleTime, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await Assert.That(run.Completion.IsCompleted).IsTrue().Because($"attempt {attempt}, run {Array.IndexOf(runs, run)}");
            }
        }
    }
}
