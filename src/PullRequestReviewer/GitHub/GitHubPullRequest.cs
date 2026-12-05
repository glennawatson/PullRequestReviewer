// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents an open pull request on GitHub.</summary>
/// <param name="Number">Pull request number.</param>
/// <param name="Title">Pull request title.</param>
/// <param name="IsDraft">Whether the pull request is marked as a draft.</param>
/// <param name="User">Pull request author.</param>
/// <param name="HtmlUrl">Optional browser URL of the pull request.</param>
/// <param name="UpdatedAt">Timestamp when the pull request was last updated.</param>
/// <param name="Head">Head branch reference.</param>
/// <param name="Base">Base branch reference.</param>
[DebuggerDisplay("GitHubPullRequest: #{Number} {Title}")]
public sealed record GitHubPullRequest(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("draft")] bool IsDraft,
    [property: JsonPropertyName("user")] GitHubUser User,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt,
    [property: JsonPropertyName("head")] GitHubBranch Head,
    [property: JsonPropertyName("base")] GitHubBranch Base);
