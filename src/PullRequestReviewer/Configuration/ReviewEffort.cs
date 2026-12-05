// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Configuration;

/// <summary>How hard the coding agent thinks before answering. Higher levels are slower and cost more.</summary>
public enum ReviewEffort
{
    /// <summary>Use the agent's own default; no option is passed.</summary>
    AgentDefault = 0,

    /// <summary>Quickest and cheapest review.</summary>
    Low = 1,

    /// <summary>Balanced speed and depth.</summary>
    Medium = 2,

    /// <summary>More thorough review.</summary>
    High = 3,

    /// <summary>Very thorough review.</summary>
    ExtraHigh = 4,

    /// <summary>The most thorough review the agent offers.</summary>
    Max = 5,
}
