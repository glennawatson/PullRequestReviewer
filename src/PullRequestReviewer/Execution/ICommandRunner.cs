// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Execution;

/// <summary>Executes external CLI binaries (<c>gh</c>, coding agents, tunnel binaries) asynchronously.</summary>
public interface ICommandRunner
{
    /// <summary>Runs a command to completion, optionally streaming output lines as they arrive.</summary>
    /// <param name="request">The command specification.</param>
    /// <param name="onOutputLine">Optional callback invoked for each standard output or error line.</param>
    /// <param name="cancellationToken">Cancels and terminates the child process.</param>
    /// <returns>The completed command result.</returns>
    Task<CommandResult> RunAsync(
        CommandRequest request,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken);

    /// <summary>Starts a long-running child process and streams its output lines.</summary>
    /// <param name="request">The command specification.</param>
    /// <param name="onOutputLine">Callback invoked for each output or error line emitted by the process.</param>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A handle controlling the running process.</returns>
    Task<IRunningProcess> StartLongRunningAsync(
        CommandRequest request,
        Action<string> onOutputLine,
        CancellationToken cancellationToken);
}
