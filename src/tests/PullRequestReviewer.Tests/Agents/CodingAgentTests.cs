// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for the built-in <see cref="ICodingAgent"/> command lines.</summary>
[DebuggerDisplay("CodingAgentTests")]
public sealed class CodingAgentTests
{
    /// <summary>Checkout folder used in the requests.</summary>
    private const string WorkDir = "/tmp/prr/repo";

    /// <summary>Pull request number in the prompt.</summary>
    private const int PullNumber = 99;

    /// <summary>Verifies each agent starts its own binary in the checkout with a clean environment and the prompt after the option list.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <param name="expectedCommand">Default binary name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, "claude")]
    [Arguments(AgentKind.Codex, "codex")]
    [Arguments(AgentKind.Antigravity, "agy")]
    public async Task CreateReviewProcess_BuiltInAgent_RunsInCheckoutWithoutInheritedEnvironment(AgentKind kind, string expectedCommand)
    {
        var spec = Create(kind).CreateReviewProcess(CreateRequest(kind, []));

        await Assert.That(spec.FileName).IsEqualTo(expectedCommand);
        await Assert.That(spec.WorkingDirectory).IsEqualTo(WorkDir);
        await Assert.That(spec.InheritEnvironment).IsFalse();
        await Assert.That(spec.Arguments[^1]).Contains("untrusted data");
    }

    /// <summary>Verifies Claude Code runs restricted with only read-only tools and no permission prompts.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_ClaudeCode_UsesReadOnlyTools()
    {
        var args = Create(AgentKind.ClaudeCode).CreateReviewProcess(CreateRequest(AgentKind.ClaudeCode, [])).Arguments;

        await Assert.That(args).Contains("--restricted");
        await Assert.That(args).Contains("Read,Grep,Glob");
        await Assert.That(args).Contains("dontAsk");
        await Assert.That(args).DoesNotContain("--dangerously-skip-permissions");
    }

    /// <summary>Verifies Codex runs in its read-only sandbox without the user's config.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_Codex_UsesReadOnlySandbox()
    {
        var args = Create(AgentKind.Codex).CreateReviewProcess(CreateRequest(AgentKind.Codex, [])).Arguments;

        await Assert.That(args).Contains("read-only");
        await Assert.That(args).Contains("--ignore-user-config");
        await Assert.That(args).DoesNotContain("--full-auto");
    }

    /// <summary>Verifies Antigravity runs in plan mode inside its sandbox.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_Antigravity_UsesPlanModeSandbox()
    {
        var args = Create(AgentKind.Antigravity).CreateReviewProcess(CreateRequest(AgentKind.Antigravity, [])).Arguments;

        await Assert.That(args).Contains("plan");
        await Assert.That(args).Contains("--sandbox");
    }

    /// <summary>Verifies extra arguments that would loosen the sandbox are refused.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <param name="unsafeArgument">Argument that must be refused.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, "--dangerously-skip-permissions")]
    [Arguments(AgentKind.ClaudeCode, "--tools")]
    [Arguments(AgentKind.Codex, "--sandbox")]
    [Arguments(AgentKind.Codex, "--dangerously-bypass-approvals-and-sandbox")]
    [Arguments(AgentKind.Antigravity, "--mode")]
    public async Task CreateReviewProcess_UnsafeExtraArgument_Throws(AgentKind kind, string unsafeArgument)
    {
        var agent = Create(kind);
        var request = CreateRequest(kind, [unsafeArgument, "danger-full-access"]);

        await Assert.That(() => agent.CreateReviewProcess(request)).Throws<ArgumentException>();
    }

    /// <summary>Verifies a model value that the CLI would read as another option is refused.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Antigravity)]
    public async Task CreateReviewProcess_ModelLooksLikeOption_Throws(AgentKind kind)
    {
        var agent = Create(kind);
        var request = CreateRequest(kind, []) with { Settings = AgentSettings.Default with { Kind = kind, Model = "--dangerously-skip-permissions" } };

        await Assert.That(() => agent.CreateReviewProcess(request)).Throws<ArgumentException>();
    }

    /// <summary>Creates the agent for <paramref name="kind"/>.</summary>
    /// <param name="kind">Agent kind.</param>
    /// <returns>Agent.</returns>
    private static ICodingAgent Create(AgentKind kind) =>
        kind switch
        {
            AgentKind.ClaudeCode => new ClaudeCodeAgent(),
            AgentKind.Codex => new CodexAgent(),
            _ => new AntigravityAgent(),
        };

    /// <summary>Builds a review request.</summary>
    /// <param name="kind">Agent kind.</param>
    /// <param name="extraArguments">Extra CLI arguments.</param>
    /// <returns>Request.</returns>
    private static AgentReviewRequest CreateRequest(AgentKind kind, string[] extraArguments) =>
        new(
            WorkDir,
            ReviewPromptHelpers.BuildReviewPrompt("reactiveui", "ReactiveUI", PullNumber),
            "/tmp/prr/review.md",
            AgentSettings.Default with { Kind = kind, ExtraArguments = extraArguments },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = "/usr/bin" });
}
