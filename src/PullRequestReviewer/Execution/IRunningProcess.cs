// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Execution;

/// <summary>Represents a running background daemon process such as a tunnel binary.</summary>
public interface IRunningProcess : IAsyncDisposable
{
    /// <summary>Gets the operating system process identifier.</summary>
    int ProcessId { get; }

    /// <summary>Gets a task that completes with the exit code when the process terminates.</summary>
    Task<int> Completion { get; }

    /// <summary>Requests termination of the running process.</summary>
    /// <param name="cancellationToken">Bounds waiting for the process to exit.</param>
    /// <returns>A task that completes when termination finishes.</returns>
    Task StopAsync(CancellationToken cancellationToken);
}
