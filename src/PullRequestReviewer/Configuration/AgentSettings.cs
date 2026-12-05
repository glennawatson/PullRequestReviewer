// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures the coding CLI agent invoked inside checked-out pull request folders.</summary>
/// <param name="Kind">Selected coding CLI agent family.</param>
/// <param name="ExecutablePath">Optional executable path override.</param>
/// <param name="Model">Optional model identifier passed via <c>--model</c>.</param>
/// <param name="ExtraArguments">Optional extra command-line flags appended before the prompt.</param>
/// <param name="TimeoutMinutes">Timeout in minutes for a single review run.</param>
/// <param name="Container">Optional settings that run the agent in its own container; <see langword="null"/> runs it on the host.</param>
/// <param name="Effort">How hard the agent thinks; <see cref="ReviewEffort.AgentDefault"/> adds no option.</param>
/// <param name="FallbackModel">Claude Code only: models to try when the main model is busy, comma-separated.</param>
/// <param name="MaxBudgetUsd">Claude Code only: the most a single review may spend on API calls, in US dollars.</param>
/// <param name="ReviewInstructions">Extra review guidance from the owner, added to the end of every review prompt.</param>
/// <param name="LocalModelProvider">Codex only: a local open-source model provider such as <c>ollama</c> or <c>lmstudio</c>.</param>
[DebuggerDisplay("AgentSettings: {Kind} (Model={Model})")]
public sealed record AgentSettings(
    AgentKind Kind,
    string? ExecutablePath,
    string? Model,
    IReadOnlyList<string> ExtraArguments,
    int TimeoutMinutes,
    AgentContainerSettings? Container = null,
    ReviewEffort Effort = ReviewEffort.AgentDefault,
    string? FallbackModel = null,
    decimal? MaxBudgetUsd = null,
    string? ReviewInstructions = null,
    string? LocalModelProvider = null)
{
    /// <summary>Default maximum minutes per review run.</summary>
    private const int DefaultTimeoutMinutesValue = 20;

    /// <summary>Gets the default maximum minutes per review run.</summary>
    public static int DefaultTimeoutMinutes => DefaultTimeoutMinutesValue;

    /// <summary>Gets the default <see cref="AgentSettings"/> instance.</summary>
    public static AgentSettings Default { get; } = new(
        AgentKind.ClaudeCode,
        ExecutablePath: null,
        Model: null,
        ExtraArguments: [],
        DefaultTimeoutMinutesValue);

    /// <summary>Gets a value indicating whether reviews run the agent in a container.</summary>
    [JsonIgnore]
    public bool RunsInContainer => Container is { Enabled: true };
}
