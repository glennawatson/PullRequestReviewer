// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Execution;

/// <summary>Represents a long-running background CLI process such as a tunnel client.</summary>
public interface IRunningProcess : IAsyncDisposable
{
    /// <summary>Gets a value indicating whether the process has exited.</summary>
    bool HasExited { get; }

    /// <summary>Stops the process and its child tree if still running.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the stop operation.</returns>
    ValueTask StopAsync(CancellationToken cancellationToken);
}
