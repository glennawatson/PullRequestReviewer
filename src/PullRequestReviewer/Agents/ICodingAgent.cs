// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary>A coding CLI that reads a checked-out pull request in a read-only mode and prints a review.</summary>
public interface ICodingAgent
{
    /// <summary>Gets the agent family handled by this implementation.</summary>
    AgentKind Kind { get; }

    /// <summary>Gets the human-readable display name.</summary>
    string DisplayName { get; }

    /// <summary>Checks whether the agent CLI binary is installed on the host.</summary>
    /// <param name="settings">Agent settings containing any explicit executable override.</param>
    /// <returns><see langword="true"/> when the executable is available; otherwise <see langword="false"/>.</returns>
    bool IsInstalled(AgentSettings settings);

    /// <summary>Builds the process that runs the agent read-only inside <see cref="AgentReviewRequest.WorkingDirectory"/>.</summary>
    /// <param name="request">Checkout folder, prompt, output file and environment for the run.</param>
    /// <returns>Configured <see cref="ProcessSpec"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <see cref="AgentSettings.ExtraArguments"/> tries to loosen the read-only lockdown.</exception>
    ProcessSpec CreateReviewProcess(AgentReviewRequest request);
}
