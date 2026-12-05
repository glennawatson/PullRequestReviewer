// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary>Abstractions for a CLI coding agent that reviews a checked-out pull request and posts the result on GitHub.</summary>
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

    /// <summary>Builds the <see cref="ProcessSpec"/> that launches the agent inside <paramref name="workingDirectory"/>.</summary>
    /// <param name="workingDirectory">Directory containing the checked-out pull request code.</param>
    /// <param name="prompt">Review instructions passed to the agent.</param>
    /// <param name="settings">Active agent settings.</param>
    /// <param name="environment">Non-interactive environment variables including <c>GH_TOKEN</c> when available.</param>
    /// <returns>Configured <see cref="ProcessSpec"/>.</returns>
    ProcessSpec CreateReviewProcess(
        string workingDirectory,
        string prompt,
        AgentSettings settings,
        IReadOnlyDictionary<string, string?> environment);
}
