// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary><see cref="ICodingAgent"/> implementation for Anthropic Claude Code (<c>claude</c>).</summary>
[DebuggerDisplay("ClaudeCodeAgent")]
public sealed class ClaudeCodeAgent : ICodingAgent
{
    /// <summary>Default CLI command name.</summary>
    private const string DefaultBinary = "claude";

    /// <inheritdoc />
    public AgentKind Kind => AgentKind.ClaudeCode;

    /// <inheritdoc />
    public string DisplayName => "Claude Code (claude)";

    /// <inheritdoc />
    public bool IsInstalled(AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return CliProcessHelpers.FindExecutable(settings.ExecutablePath, DefaultBinary) is not null;
    }

    /// <inheritdoc />
    public ProcessSpec CreateReviewProcess(
        string workingDirectory,
        string prompt,
        AgentSettings settings,
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);

        var command = CliProcessHelpers.ChooseCommand(settings.ExecutablePath, DefaultBinary);
        var args = new List<string> { "-p", "--dangerously-skip-permissions" };
        CliProcessHelpers.AppendOption(args, "--model", settings.Model);
        CliProcessHelpers.AppendAll(args, settings.ExtraArguments);
        args.Add(prompt);

        return new(command, args, workingDirectory, environment);
    }
}
