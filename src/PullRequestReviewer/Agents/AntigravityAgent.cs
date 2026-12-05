// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary><see cref="ICodingAgent"/> implementation for the Antigravity CLI (<c>agy</c>).</summary>
[DebuggerDisplay("AntigravityAgent")]
public sealed class AntigravityAgent : ICodingAgent
{
    /// <summary>Default CLI command name.</summary>
    private const string DefaultBinary = "agy";

    /// <summary>Options this agent sets itself; Admin Mode extra arguments may not override them.</summary>
    private static readonly string[] LockedOptions =
    [
        "--mode", "--sandbox", "--settings", "--add-dir", "--print", "--prompt", "-p", "--prompt-interactive", "-i",
        "--remote-agent", "--remote-control", "--dangerously-skip-permissions", "--disable-slash-commands", "--agent",
        "--continue", "-c", "--conversation", "--resume", "-r", "--project", "--new-project",
    ];

    /// <inheritdoc />
    public AgentKind Kind => AgentKind.Antigravity;

    /// <inheritdoc />
    public string DisplayName => "Antigravity CLI (agy)";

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

        // Plan mode only reads and plans; --sandbox restricts the terminal. agy uses Go-style flags, so -p takes
        // the prompt as its value and must come last.
        var args = new List<string> { "--mode", "plan", "--sandbox", "--disable-slash-commands" };
        CliProcessHelpers.AppendOption(args, "--model", settings.Model);
        CliProcessHelpers.AppendOption(args, "--effort", AgentOptionValues.EffortName(settings.Effort));
        args.AddRange(AgentArgumentGuard.RequireSafe(settings.ExtraArguments, LockedOptions));
        args.Add("-p");
        args.Add(request.Prompt);

        return new(command, args, request.WorkingDirectory, request.Environment, InheritEnvironment: false);
    }
}
