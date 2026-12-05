// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Execution;

/// <summary>Describes an external command invocation using explicit argument lists rather than shell interpolation.</summary>
/// <param name="FileName">The executable path or binary name.</param>
/// <param name="Arguments">The individual command-line arguments.</param>
/// <param name="WorkingDirectory">The optional working directory.</param>
/// <param name="StandardInput">Optional standard input text piped to the process and closed.</param>
/// <param name="EnvironmentOverrides">Optional environment variable overrides for the child process.</param>
[DebuggerDisplay("CommandRequest: {FileName} (Args={Arguments.Count})")]
public sealed record CommandRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    string? StandardInput = null,
    IReadOnlyDictionary<string, string?>? EnvironmentOverrides = null);
