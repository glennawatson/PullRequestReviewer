// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Execution;

/// <summary>Captures the completed exit status and output streams of an external command.</summary>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="StandardOutput">The captured standard output text.</param>
/// <param name="StandardError">The captured standard error text.</param>
[DebuggerDisplay("CommandResult: ExitCode={ExitCode}")]
public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>Gets a value indicating whether the process exited with code zero.</summary>
    public bool IsSuccess => ExitCode == 0;
}
