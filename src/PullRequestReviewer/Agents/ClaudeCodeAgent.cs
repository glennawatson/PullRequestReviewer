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

    /// <summary>Options this agent sets itself; Admin Mode extra arguments may not override them.</summary>
    private static readonly string[] LockedOptions =
    [
        "--restricted", "--tools", "--allowedTools", "--allowed-tools", "--disallowedTools", "--disallowed-tools",
        "--permission-mode", "--permission-prompts", "--add-dir", "--mcp-config", "--strict-mcp-config", "--settings",
        "--setting-sources", "--plugin-dir", "--dangerously-skip-permissions",
    ];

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
    public ProcessSpec CreateReviewProcess(AgentReviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.WorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);

        var settings = request.Settings;
        var command = CliProcessHelpers.ChooseCommand(settings.ExecutablePath, DefaultBinary);

        // --restricted removes every code-running tool, ignores user, project and local settings files (so a
        // pull request cannot add hooks) and confines the file tools to the checkout. Only read tools remain.
        var args = new List<string>
        {
            "-p",
            "--restricted",
            "--strict-mcp-config",
            "--tools", "Read,Grep,Glob",
            "--permission-mode", "dontAsk",
            "--permission-prompts", "none",
            "--no-session-persistence",
        };

        CliProcessHelpers.AppendOption(args, "--model", settings.Model);
        args.AddRange(AgentArgumentGuard.RequireSafe(settings.ExtraArguments, LockedOptions));

        // "--" ends option parsing, so a variadic option such as --tools cannot swallow the prompt.
        args.Add("--");
        args.Add(request.Prompt);

        return new(command, args, request.WorkingDirectory, request.Environment, InheritEnvironment: false);
    }
}
