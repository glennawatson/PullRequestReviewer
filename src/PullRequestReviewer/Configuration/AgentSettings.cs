// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures the coding CLI agent invoked inside checked-out pull request folders.</summary>
[DebuggerDisplay("AgentSettings: {Kind} (Model={Model})")]
public sealed record AgentSettings
{
    /// <summary>Default maximum minutes per review run.</summary>
    private const int DefaultTimeoutMinutesValue = 20;

    /// <summary>Gets the default maximum minutes per review run.</summary>
    public static int DefaultTimeoutMinutes => DefaultTimeoutMinutesValue;

    /// <summary>Gets the selected coding CLI agent family.</summary>
    public AgentKind Kind { get; init; } = AgentKind.ClaudeCode;

    /// <summary>Gets an optional executable path override.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Gets an optional model identifier passed via <c>--model</c>.</summary>
    public string? Model { get; init; }

    /// <summary>Gets optional extra command-line flags appended before the prompt.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];

    /// <summary>Gets the timeout in minutes for a single review run.</summary>
    public int TimeoutMinutes { get; init; } = DefaultTimeoutMinutesValue;
}
