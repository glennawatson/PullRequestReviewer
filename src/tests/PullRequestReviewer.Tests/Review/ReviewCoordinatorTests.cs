// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Dependencies;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Tests.Review;

/// <summary>Verifies the end-to-end review pipeline, sandbox credential passthrough, scratch dependency enforcement and <c>gh</c> publishing.</summary>
public sealed class ReviewCoordinatorTests
{
    /// <summary>Sample allowed owner login.</summary>
    private const string OwnerLogin = "glennawatson";

    /// <summary>JSON media type header value.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>Sample pull request number.</summary>
    private const int SamplePullNumber = 7;

    /// <summary>Verifies that a dependency update PR fails verification without publishing when the agent leaves the scratch folder empty.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Enqueue_EmptyScratchOnDependencyUpdate_FailsVerificationWithoutPublishing(CancellationToken cancellationToken)
    {
        var scratchRoot = Path.Combine(Path.GetTempPath(), $"prr-test-{Guid.NewGuid():N}");
        try
        {
            var state = new StubAgentExecutionState { PopulateScratch = false };
            var runner = new FakeCommandRunner((cmd, ct) => SimulateCliCommandAsync(cmd, state, ct));
            using var gitHubHttp = CreateStubGitHubHttpClient();
            var gitHubApi = ReviewerRefitFactory.CreateGitHubApi(gitHubHttp);
            var options = new ReviewerOptions { AllowedPersonalOwners = [OwnerLogin], ScratchRootDirectory = scratchRoot, Agent = new() { Kind = AgentKind.Codex } };
            var policy = new AllowedSourcePolicy(options);
            var scratchManager = new ScratchWorkspaceManager(options);
            using var gitHubCli = new GitHubCliService(options, runner);
            var agentRunner = new CliAgentReviewRunner(options, runner, scratchManager, gitHubCli);
            using var auditLog = new SecurityAuditLog();
            using var coordinator = new ReviewCoordinator(options, policy, gitHubApi, scratchManager, agentRunner, gitHubCli, auditLog);

            var queued = coordinator.Enqueue(new(OwnerLogin, "HyperPDFLibrary", SamplePullNumber));
            var completed = await coordinator.WaitForCompletionAsync(queued.JobId, cancellationToken).ConfigureAwait(false);

            await Assert.That(completed.Stage).IsEqualTo(ReviewStage.Failed);
            await Assert.That(state.PublishedViaGh).IsFalse();
        }
        finally
        {
            if (Directory.Exists(scratchRoot))
            {
                Directory.Delete(scratchRoot, recursive: true);
            }
        }
    }

    /// <summary>Verifies that populating scratch dependencies and passing verification publishes the review via <c>gh pr review</c>.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Enqueue_PopulatedScratchAndVerifiedDraft_PublishesViaGhCli(CancellationToken cancellationToken)
    {
        var scratchRoot = Path.Combine(Path.GetTempPath(), $"prr-test-{Guid.NewGuid():N}");
        try
        {
            var state = new StubAgentExecutionState { PopulateScratch = true };
            var runner = new FakeCommandRunner((cmd, ct) => SimulateCliCommandAsync(cmd, state, ct));
            using var gitHubHttp = CreateStubGitHubHttpClient();
            var gitHubApi = ReviewerRefitFactory.CreateGitHubApi(gitHubHttp);
            var options = new ReviewerOptions { AllowedPersonalOwners = [OwnerLogin], ScratchRootDirectory = scratchRoot, Agent = new() { Kind = AgentKind.Codex } };
            var policy = new AllowedSourcePolicy(options);
            var scratchManager = new ScratchWorkspaceManager(options);
            using var gitHubCli = new GitHubCliService(options, runner);
            var agentRunner = new CliAgentReviewRunner(options, runner, scratchManager, gitHubCli);
            using var auditLog = new SecurityAuditLog();
            using var coordinator = new ReviewCoordinator(options, policy, gitHubApi, scratchManager, agentRunner, gitHubCli, auditLog);

            var queued = coordinator.Enqueue(new(OwnerLogin, "HyperPDFLibrary", SamplePullNumber));
            var completed = await coordinator.WaitForCompletionAsync(queued.JobId, cancellationToken).ConfigureAwait(false);

            await Assert.That(completed.Stage).IsEqualTo(ReviewStage.Completed);
            await Assert.That(completed.VerificationPassed).IsTrue();
            await Assert.That(completed.ScratchFilesCount).IsEqualTo(1);
            await Assert.That(state.PublishedViaGh).IsTrue();
            await Assert.That(completed.PublishedReviewUrl).Contains("pullrequestreview-1");
        }
        finally
        {
            if (Directory.Exists(scratchRoot))
            {
                Directory.Delete(scratchRoot, recursive: true);
            }
        }
    }

    /// <summary>Simulates <c>gh</c> and <c>codex</c> CLI invocations during coordinator tests.</summary>
    /// <param name="cmd">Command request.</param>
    /// <param name="state">Mutable test state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Simulated command result.</returns>
    private static async Task<CommandResult> SimulateCliCommandAsync(
        CommandRequest cmd,
        StubAgentExecutionState state,
        CancellationToken cancellationToken)
    {
        if (cmd.FileName == "gh" && cmd.Arguments is ["auth", "token"])
        {
            return new(0, "gho_testtoken123", string.Empty);
        }

        if (cmd.FileName == "gh" && cmd.Arguments is ["api", "user"])
        {
            return new(0, """{"login":"glennawatson","name":"Glenn Watson","email":"glenn@example.com"}""", string.Empty);
        }

        if (cmd.FileName == "codex")
        {
            return await SimulateCodexInvocationAsync(cmd, state, cancellationToken).ConfigureAwait(false);
        }

        if (cmd.FileName == "gh" && cmd.Arguments is ["pr", "review", ..])
        {
            state.PublishedViaGh = true;
            return new(0, string.Empty, string.Empty);
        }

        return cmd.FileName == "gh" && cmd.Arguments is ["pr", "view", ..]
            ? new(0, """{"url":"https://github.com/glennawatson/HyperPDFLibrary/pull/7#pullrequestreview-1"}""", string.Empty)
            : new(0, string.Empty, string.Empty);
    }

    /// <summary>Simulates a <c>codex</c> draft or verification run inside the scratch workspace.</summary>
    /// <param name="cmd">Command request.</param>
    /// <param name="state">Mutable test state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Simulated command result.</returns>
    private static async Task<CommandResult> SimulateCodexInvocationAsync(
        CommandRequest cmd,
        StubAgentExecutionState state,
        CancellationToken cancellationToken)
    {
        var hasTokenPassthrough = cmd.EnvironmentOverrides is not null
            && cmd.EnvironmentOverrides.TryGetValue("GH_TOKEN", out var passedToken)
            && passedToken == "gho_testtoken123";
        if (!hasTokenPassthrough)
        {
            return new(1, string.Empty, "Missing GH_TOKEN passthrough in agent sandbox");
        }

        var workDir = cmd.WorkingDirectory!;
        if (state.PopulateScratch)
        {
            var depFile = Path.Combine(workDir, "dependencies", "Refit.17.1.0.nupkg.inspected");
            await File.WriteAllTextAsync(depFile, "checked", cancellationToken).ConfigureAwait(false);
        }

        var draftPath = Path.Combine(workDir, "draft-review.md");
        var verifiedPath = Path.Combine(workDir, "verified-review.md");
        var targetFile = !File.Exists(draftPath) ? draftPath : verifiedPath;
        var content = !File.Exists(draftPath)
            ? "VERDICT: COMMENT\nVerified Refit 17.1.0 in scratch folder; net10.0 and net11.0 targets intact."
            : "VERIFICATION_STATUS: PASS\nVERDICT: COMMENT\nVerified Refit 17.1.0 in scratch folder; net10.0 and net11.0 targets intact.";

        await File.WriteAllTextAsync(targetFile, content, cancellationToken).ConfigureAwait(false);
        return new(0, "ok", string.Empty);
    }

    /// <summary>Creates an in-memory <see cref="HttpClient"/> serving fake PR metadata and a CPM dependency patch.</summary>
    /// <returns>Configured stub HTTP client.</returns>
    private static HttpClient CreateStubGitHubHttpClient()
    {
        var handler = new FakeHttpHandler(static req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/pulls/7", StringComparison.Ordinal))
            {
                const string pullRequestJson =
                    """
                    {"number":7,"title":"build(deps): bump Refit to 17.1.0","state":"open","user":{"login":"renovate[bot]"},
                    "html_url":"https://github.com/glennawatson/HyperPDFLibrary/pull/7","labels":[{"name":"dependencies"}],
                    "head":{"ref":"renovate/refit","sha":"abc1234"},"base":{"ref":"main","sha":"def5678"}}
                    """;
                return new(HttpStatusCode.OK) { Content = new StringContent(pullRequestJson, Encoding.UTF8, JsonMediaType) };
            }

            const string filesJson =
                """
                [{"filename":"src/Directory.Packages.props","status":"modified",
                "patch":"@@ -1,1 +1,1 @@\n- <PackageVersion Include=\"Refit\" Version=\"17.0.0\" />\n+ <PackageVersion Include=\"Refit\" Version=\"17.1.0\" />"}]
                """;
            return path.EndsWith("/pulls/7/files", StringComparison.Ordinal)
                ? new(HttpStatusCode.OK) { Content = new StringContent(filesJson, Encoding.UTF8, JsonMediaType) }
                : new(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, JsonMediaType) };
        });

        return new(handler) { BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress };
    }

    /// <summary>Mutable test flags shared with the simulated CLI runner.</summary>
    private sealed class StubAgentExecutionState
    {
        /// <summary>Gets or sets a value indicating whether scratch files should be written.</summary>
        public bool PopulateScratch { get; set; }

        /// <summary>Gets or sets a value indicating whether <c>gh pr review</c> was called.</summary>
        public bool PublishedViaGh { get; set; }
    }

    /// <summary>Fake command runner delegating to an async test callback.</summary>
    /// <param name="handler">Async command responder.</param>
    private sealed class FakeCommandRunner(
        Func<CommandRequest, CancellationToken, Task<CommandResult>> handler) : ICommandRunner
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<CommandResult> RunAsync(CommandRequest request, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);

        /// <inheritdoc/>
        public Task<IRunningProcess> StartLongRunningAsync(CommandRequest request, Action<string> onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>Fake HTTP message handler for in-memory Refit calls.</summary>
    /// <param name="handler">Synchronous HTTP responder.</param>
    private sealed class FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
