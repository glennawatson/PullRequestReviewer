// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Represents a real-time progress or log notification emitted by a review job.</summary>
/// <param name="JobId">The review job identifier.</param>
/// <param name="Index">Zero-based monotonic sequence index within the job.</param>
/// <param name="Timestamp">When the event occurred in UTC.</param>
/// <param name="Stage">The stage active when the event was emitted.</param>
/// <param name="Message">The progress or diagnostic message.</param>
/// <param name="IsError">Whether the message represents an error condition.</param>
[DebuggerDisplay("ReviewJobEvent: [{Index}] {Stage}: {Message}")]
public sealed record ReviewJobEvent(
    string JobId,
    int Index,
    DateTimeOffset Timestamp,
    ReviewStage Stage,
    string Message,
    bool IsError = false);
