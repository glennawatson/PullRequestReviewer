// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Execution;

/// <summary>Runs short-lived and long-running external CLI processes with reactive line streaming.</summary>
public interface IProcessRunner
{
    /// <summary>Runs a process to completion and forwards each output line to <paramref name="outputObserver"/>.</summary>
    /// <param name="spec">Process specification.</param>
    /// <param name="outputObserver">Optional observer receiving live stdout and stderr lines.</param>
    /// <param name="cancellationToken">Cancels and terminates the process tree.</param>
    /// <returns>Completed process output and exit status.</returns>
    Task<ProcessResult> RunAsync(
        ProcessSpec spec,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken);

    /// <summary>Starts a background process and forwards each output line to <paramref name="outputObserver"/>.</summary>
    /// <param name="spec">Process specification.</param>
    /// <param name="outputObserver">Observer receiving live stdout and stderr lines.</param>
    /// <param name="cancellationToken">Cancels process startup.</param>
    /// <returns>Running process handle.</returns>
    Task<IRunningProcess> StartAsync(
        ProcessSpec spec,
        IObserver<string> outputObserver,
        CancellationToken cancellationToken);
}
