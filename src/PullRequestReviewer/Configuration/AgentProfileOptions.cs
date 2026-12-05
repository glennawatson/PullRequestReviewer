// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures the local CLI coding agent that drafts and verifies reviews.</summary>
[DebuggerDisplay("AgentProfileOptions: {Kind}")]
public sealed record AgentProfileOptions
{
    /// <summary>Default per-invocation timeout in minutes.</summary>
    private const int DefaultTimeoutMinutesValue = 15;

    /// <summary>Gets the default per-invocation timeout in minutes.</summary>
    public static int DefaultTimeoutMinutes => DefaultTimeoutMinutesValue;

    /// <summary>Gets the CLI agent family to invoke.</summary>
    public AgentKind Kind { get; init; } = AgentKind.ClaudeCode;

    /// <summary>Gets an explicit path or binary name override; defaults to the standard binary for <see cref="Kind"/>.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Gets an optional model identifier passed to the agent CLI.</summary>
    public string? Model { get; init; }

    /// <summary>Gets extra command-line arguments appended before the prompt.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];

    /// <summary>Gets the maximum duration in minutes allowed for a single agent invocation.</summary>
    public int TimeoutMinutes { get; init; } = DefaultTimeoutMinutesValue;

    /// <summary>Gets the sandbox isolation and GitHub credential passthrough settings.</summary>
    public AgentSandboxOptions Sandbox { get; init; } = new();
}
