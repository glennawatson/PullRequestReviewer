// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="ICodingAgent"/> implementations and <see cref="PullRequestReviewDispatcher"/>.</summary>
[DebuggerDisplay("PullRequestReviewDispatcherTests")]
public sealed class PullRequestReviewDispatcherTests
{
    /// <summary>Sample allowed GitHub organisation.</summary>
    private const string AllowedOrg = "reactiveui";

    /// <summary>Sample PR number for prompt construction.</summary>
    private const int PromptPullNumber = 99;

    /// <summary>Sample PR number for dispatcher execution.</summary>
    private const int DispatchedPullNumber = 55;

    /// <summary>Verifies all three built-in <see cref="ICodingAgent"/> implementations build unrestricted review commands targeting the checkout directory.</summary>
    /// <param name="kind">Agent kind under test.</param>
    /// <param name="expectedCommand">Expected default binary name.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, "claude")]
    [Arguments(AgentKind.Codex, "codex")]
    [Arguments(AgentKind.Antigravity, "agy")]
    public async Task CreateReviewProcess_BuiltInAgents_TargetsWorkingDirectoryWithPrompt(
        AgentKind kind,
        string expectedCommand,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ICodingAgent agent = kind switch
        {
            AgentKind.ClaudeCode => new ClaudeCodeAgent(),
            AgentKind.Codex => new CodexAgent(),
            _ => new AntigravityAgent(),
        };

        var prompt = ReviewPromptHelpers.BuildReviewPrompt(AllowedOrg, "ReactiveUI", PromptPullNumber);
        var settings = AgentSettings.Default with { Kind = kind, Model = "sonnet" };
        var spec = agent.CreateReviewProcess("/tmp/worktree", prompt, settings, new Dictionary<string, string?>());

        await Assert.That(spec.FileName).IsEqualTo(expectedCommand);
        await Assert.That(spec.WorkingDirectory).IsEqualTo("/tmp/worktree");
        await Assert.That(prompt).Contains("gh pr review 99 --repo reactiveui/ReactiveUI");
        await Assert.That(prompt).Contains("--approve");
        await Assert.That(prompt).Contains("--comment");
    }

    /// <summary>Verifies <see cref="PullRequestReviewDispatcher"/> checks out the PR into a temp folder, streams agent output, and removes the folder on exit.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_AllowedOwner_ClonesRunsAgentStreamsLogsAndDeletesTempDirectory(CancellationToken cancellationToken)
    {
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-disp-{Guid.NewGuid():N}.json");
        string? observedAgentWorkDir = null;

        try
        {
            var runner = new FakeProcessRunner(
                (spec, observer) =>
                {
                    observer?.OnNext($"exec: {spec.FileName}");
                    if (spec.FileName == "claude")
                    {
                        observedAgentWorkDir = spec.WorkingDirectory;
                        observer?.OnNext("Posted approval via gh pr review --approve.");
                    }

                    return new ProcessResult(0, "ok", string.Empty);
                },
                []);

            var settings = ReviewerSettings.Default with
            {
                AllowedOwners = [AllowedOrg],
                GitHubToken = "ghs_test",
                Agent = AgentSettings.Default with { Kind = AgentKind.ClaudeCode },
            };

            using var store = new ReviewerSettingsStore(settings, tempConfig);
            using var dispatcher = new PullRequestReviewDispatcher(store, runner);

            var streamedLines = new List<string>();
            var run = dispatcher.Dispatch(new(AllowedOrg, "ReactiveUI", DispatchedPullNumber), "alice");
            using var lineSub = run.OutputLines.Subscribe(streamedLines.Add);

            await run.Completion.WaitAsync(cancellationToken);

            await Assert.That(run.Status).IsEqualTo(ReviewRunStatus.Completed);
            await Assert.That(observedAgentWorkDir).IsNotNull();
            await Assert.That(Directory.Exists(observedAgentWorkDir!)).IsFalse();
            await Assert.That(streamedLines).Contains("Posted approval via gh pr review --approve.");
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }

    /// <summary>Verifies <see cref="PullRequestReviewDispatcher.Dispatch(PullRequestTarget)"/> rejects owners outside <see cref="ReviewerSettings.AllowedOwners"/>.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_DisallowedOwner_ThrowsUnauthorizedAccessException(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-unauth-{Guid.NewGuid():N}.json");
        try
        {
            var seed = ReviewerSettings.Default with { AllowedOwners = [AllowedOrg] };
            using var store = new ReviewerSettingsStore(seed, tempConfig);
            using var dispatcher = new PullRequestReviewDispatcher(store, new FakeProcessRunner());

            await Assert.That(() => dispatcher.Dispatch(new("someone-else", "Repo", 1)))
                .Throws<UnauthorizedAccessException>();
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }
}
