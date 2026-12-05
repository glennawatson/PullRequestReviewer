// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Execution;

/// <summary>Describes an external CLI command invocation.</summary>
/// <param name="FileName">Executable name or absolute file path.</param>
/// <param name="Arguments">Separated command-line arguments.</param>
/// <param name="WorkingDirectory">Optional working directory for the child process.</param>
/// <param name="Environment">Optional environment variable overrides.</param>
/// <param name="InheritEnvironment">When <see langword="false"/>, the child process starts with only <paramref name="Environment"/> instead of a copy of this process's environment.</param>
[DebuggerDisplay("ProcessSpec: {FileName} (Args={Arguments.Count})")]
public sealed record ProcessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string?>? Environment = null,
    bool InheritEnvironment = true);
