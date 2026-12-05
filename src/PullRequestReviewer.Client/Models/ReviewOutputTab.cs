// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Client.Models;

/// <summary>Selects which detail pane is shown inside the active review inspector.</summary>
public enum ReviewOutputTab
{
    /// <summary>Real-time chronological execution log events.</summary>
    LiveEvents = 0,

    /// <summary>Verified markdown review body prepared for GitHub publication.</summary>
    VerifiedMarkdown = 1,

    /// <summary>Verification pass notes comparing review claims against the diff and scratch artifacts.</summary>
    VerificationNotes = 2,
}
