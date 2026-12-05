// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Review;

/// <summary>Identifies the GitHub review action selected for submission.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewVerdict>))]
public enum ReviewVerdict
{
    /// <summary>Posts a review comment without approving or blocking merge.</summary>
    Comment = 0,

    /// <summary>Requests changes on the pull request.</summary>
    RequestChanges = 1,

    /// <summary>Approves the pull request (permitted only when explicitly enabled in host configuration).</summary>
    Approve = 2,
}
