// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Agents;

/// <summary>Lifecycle status of a dispatched pull request review run.</summary>
public enum ReviewRunStatus
{
    /// <summary>Waiting for an execution slot.</summary>
    Queued = 0,

    /// <summary>Checking out the pull request and running the coding agent.</summary>
    Running = 1,

    /// <summary>Agent exited cleanly after reviewing the pull request.</summary>
    Completed = 2,

    /// <summary>Checkout or agent process failed.</summary>
    Failed = 3,

    /// <summary>Run was cancelled by the user.</summary>
    Canceled = 4,
}
