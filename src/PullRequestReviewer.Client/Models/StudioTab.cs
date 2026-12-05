// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Client.Models;

/// <summary>Identifies the active top-level workspace tab in the studio UI.</summary>
public enum StudioTab
{
    /// <summary>Repository search, pull request selection and live review execution.</summary>
    ReviewStudio = 0,

    /// <summary>Owner-only administrative configuration, tunnel sharing and invitation controls.</summary>
    AdminMode = 1,

    /// <summary>Self-describing agentic API manifest and client integration snippets.</summary>
    AgenticApi = 2,
}
