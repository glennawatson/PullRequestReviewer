// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Carries cursor-polled progress events and latest summary for transports that buffer SSE (such as Cloudflare Quick Tunnels).</summary>
/// <param name="Summary">The current review job summary.</param>
/// <param name="Events">Events emitted at or after the caller's requested index.</param>
/// <param name="NextIndex">The cursor value to pass on the next poll.</param>
[DebuggerDisplay("ReviewEventFeedSlice: {Summary.JobId} NextIndex={NextIndex}")]
public sealed record ReviewEventFeedSlice(
    ReviewJobSummary Summary,
    IReadOnlyList<ReviewJobEvent> Events,
    int NextIndex);
