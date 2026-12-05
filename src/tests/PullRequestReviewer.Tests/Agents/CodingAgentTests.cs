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

    /// <summary>Spending limit for one review.</summary>
    private const decimal Budget = 2.5M;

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
        await Assert.That(args).Contains("--safe-mode");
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
        await Assert.That(args).Contains("--ignore-rules");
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

    /// <summary>Verifies Claude Code gets effort, fallback models and a spending limit only when they are set.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_ClaudeTuning_AddsOptions()
    {
        var settings = AgentSettings.Default with { Effort = ReviewEffort.High, FallbackModel = "sonnet", MaxBudgetUsd = Budget };
        var joined = string.Join(' ', Create(AgentKind.ClaudeCode).CreateReviewProcess(CreateRequest(AgentKind.ClaudeCode, []) with { Settings = settings }).Arguments);

        await Assert.That(joined).Contains("--effort high");
        await Assert.That(joined).Contains("--fallback-model sonnet");
        await Assert.That(joined).Contains("--max-budget-usd 2.5");
    }

    /// <summary>Verifies Codex maps effort to its reasoning setting and can use a local model.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_CodexTuning_AddsReasoningAndLocalModel()
    {
        var settings = AgentSettings.Default with { Kind = AgentKind.Codex, Effort = ReviewEffort.Max, LocalModelProvider = " Ollama " };
        var joined = string.Join(' ', Create(AgentKind.Codex).CreateReviewProcess(CreateRequest(AgentKind.Codex, []) with { Settings = settings }).Arguments);

        await Assert.That(joined).Contains("--config model_reasoning_effort=\"xhigh\"");
        await Assert.That(joined).Contains("--oss --local-provider ollama");
    }

    /// <summary>Verifies Antigravity gets the effort option.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_AntigravityTuning_AddsEffort()
    {
        var settings = AgentSettings.Default with { Kind = AgentKind.Antigravity, Effort = ReviewEffort.Low };
        var joined = string.Join(' ', Create(AgentKind.Antigravity).CreateReviewProcess(CreateRequest(AgentKind.Antigravity, []) with { Settings = settings }).Arguments);

        await Assert.That(joined).Contains("--effort low");
    }

    /// <summary>Verifies default settings add no tuning options, so only what the owner changed is passed.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Antigravity)]
    public async Task CreateReviewProcess_DefaultSettings_AddNoTuningOptions(AgentKind kind)
    {
        var args = Create(kind).CreateReviewProcess(CreateRequest(kind, [])).Arguments;

        await Assert.That(args).DoesNotContain("--effort");
        await Assert.That(args).DoesNotContain("--fallback-model");
        await Assert.That(args).DoesNotContain("--max-budget-usd");
        await Assert.That(args).DoesNotContain("--oss");
    }

    /// <summary>Verifies an unknown local model provider and a zero spending limit are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateReviewProcess_InvalidTuning_Throws()
    {
        var codex = CreateRequest(AgentKind.Codex, []) with { Settings = AgentSettings.Default with { Kind = AgentKind.Codex, LocalModelProvider = "llamafile" } };
        var claude = CreateRequest(AgentKind.ClaudeCode, []) with { Settings = AgentSettings.Default with { MaxBudgetUsd = decimal.Zero } };

        await Assert.That(() => Create(AgentKind.Codex).CreateReviewProcess(codex)).Throws<ArgumentException>();
        await Assert.That(() => Create(AgentKind.ClaudeCode).CreateReviewProcess(claude)).Throws<ArgumentException>();
    }

    /// <summary>Verifies safe extra options are passed through, trimmed, and blank ones are skipped.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Antigravity)]
    public async Task CreateReviewProcess_SafeExtraArgument_IsPassed(AgentKind kind)
    {
        var args = Create(kind).CreateReviewProcess(CreateRequest(kind, [" --verbose ", "  "])).Arguments;

        await Assert.That(args).Contains("--verbose");
        await Assert.That(args).DoesNotContain("  ");
    }

    /// <summary>Verifies every option Admin offers as a choice keeps the lockdown, reaches the command, and is recognised with or without a value.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Antigravity)]
    public async Task CreateReviewProcess_OfferedOptions_ArePassed(AgentKind kind)
    {
        var offered = AgentExtraOptionCatalog.For(kind);
        var arguments = new string[offered.Count];
        for (var i = 0; i < offered.Count; i++)
        {
            arguments[i] = offered[i].Argument;
        }

        var args = Create(kind).CreateReviewProcess(CreateRequest(kind, arguments)).Arguments;

        foreach (var option in offered)
        {
            await Assert.That(args).Contains(option.Argument);
            await Assert.That(option.Matches(option.Name)).IsTrue();
            await Assert.That(option.Matches($"{option.Name}=other")).IsTrue();
            await Assert.That(option.Matches($"{option.Name}-more")).IsFalse();
            await Assert.That(option.Description).IsNotEmpty();
        }
    }

    /// <summary>Verifies options from each CLI's own help that do not loosen the lockdown pass through Extra options.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <param name="option">Option taken from the CLI's <c>--help</c>.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, "--append-system-prompt=Focus on thread safety.")]
    [Arguments(AgentKind.ClaudeCode, "--betas=example-beta")]
    [Arguments(AgentKind.ClaudeCode, "--no-chrome")]
    [Arguments(AgentKind.ClaudeCode, "--disable-slash-commands")]
    [Arguments(AgentKind.Codex, "--skip-git-repo-check")]
    [Arguments(AgentKind.Codex, "--strict-config")]
    [Arguments(AgentKind.Codex, "--color=never")]
    [Arguments(AgentKind.Antigravity, "--print-timeout=20m")]
    [Arguments(AgentKind.Antigravity, "--log-file=/tmp/agy.log")]
    public async Task CreateReviewProcess_CliOptionThatKeepsLockdown_IsPassed(AgentKind kind, string option)
    {
        var args = Create(kind).CreateReviewProcess(CreateRequest(kind, [option])).Arguments;

        await Assert.That(args).Contains(option);
    }

    /// <summary>Verifies each agent reports its kind and name, and finds an executable set by path.</summary>
    /// <param name="kind">Agent under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Antigravity)]
    public async Task IsInstalled_ExistingExecutablePath_ReturnsTrue(AgentKind kind)
    {
        var agent = Create(kind);

        await Assert.That(agent.Kind).IsEqualTo(kind);
        await Assert.That(agent.DisplayName).IsNotEmpty();
        await Assert.That(agent.IsInstalled(AgentSettings.Default with { ExecutablePath = Environment.ProcessPath })).IsTrue();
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
    [Arguments(AgentKind.ClaudeCode, "--allow-dangerously-skip-permissions")]
    [Arguments(AgentKind.ClaudeCode, "--agents")]
    [Arguments(AgentKind.ClaudeCode, "--plugin-url=https://example.com/p.zip")]
    [Arguments(AgentKind.ClaudeCode, "--resume")]
    [Arguments(AgentKind.ClaudeCode, "-c")]
    [Arguments(AgentKind.ClaudeCode, "--worktree")]
    [Arguments(AgentKind.ClaudeCode, "--remote-control")]
    [Arguments(AgentKind.Codex, "--approve-for-me")]
    [Arguments(AgentKind.Codex, "--trust")]
    [Arguments(AgentKind.Codex, "--enable=web_search")]
    [Arguments(AgentKind.Codex, "--remote")]
    [Arguments(AgentKind.Antigravity, "--agent")]
    [Arguments(AgentKind.Antigravity, "--conversation")]
    [Arguments(AgentKind.Antigravity, "--project")]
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
