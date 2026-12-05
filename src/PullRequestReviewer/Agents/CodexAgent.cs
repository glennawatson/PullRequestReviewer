// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary><see cref="ICodingAgent"/> implementation for OpenAI Codex CLI (<c>codex</c>).</summary>
[DebuggerDisplay("CodexAgent")]
public sealed class CodexAgent : ICodingAgent
{
    /// <summary>Default CLI command name.</summary>
    private const string DefaultBinary = "codex";

    /// <summary>Options this agent sets itself; Admin Mode extra arguments may not override them.</summary>
    private static readonly string[] LockedOptions =
    [
        "--sandbox", "-s", "--cd", "-C", "--output-last-message", "-o", "--config", "-c", "--profile", "-p",
        "--full-auto", "--add-dir", "--dangerously-bypass-approvals-and-sandbox",
    ];

    /// <inheritdoc />
    public AgentKind Kind => AgentKind.Codex;

    /// <inheritdoc />
    public string DisplayName => "Codex CLI (codex)";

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
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReviewOutputPath);

        var settings = request.Settings;
        var command = CliProcessHelpers.ChooseCommand(settings.ExecutablePath, DefaultBinary);

        // The read-only sandbox blocks writes and network access for commands the model runs. Ignoring the user
        // config keeps the owner's own MCP servers away from untrusted pull request content.
        var args = new List<string>
        {
            "exec",
            "--sandbox", "read-only",
            "--skip-git-repo-check",
            "--ephemeral",
            "--ignore-user-config",
            "--cd", request.WorkingDirectory,
            "--output-last-message", request.ReviewOutputPath,
        };

        CliProcessHelpers.AppendOption(args, "--model", settings.Model);
        args.AddRange(AgentArgumentGuard.RequireSafe(settings.ExtraArguments, LockedOptions));
        args.Add("--");
        args.Add(request.Prompt);

        return new(command, args, request.WorkingDirectory, request.Environment, InheritEnvironment: false);
    }
}
