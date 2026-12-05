// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents an open pull request on GitHub.</summary>
[DebuggerDisplay("GitHubPullRequest: #{Number} {Title}")]
public sealed record GitHubPullRequest
{
    /// <summary>Gets the pull request number.</summary>
    [JsonPropertyName("number")]
    public int Number { get; init; }

    /// <summary>Gets the pull request title.</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the pull request is marked as a draft.</summary>
    [JsonPropertyName("draft")]
    public bool IsDraft { get; init; }

    /// <summary>Gets the pull request author.</summary>
    [JsonPropertyName("user")]
    public GitHubUser User { get; init; } = new();

    /// <summary>Gets the browser URL of the pull request.</summary>
    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; init; } = string.Empty;

    /// <summary>Gets the timestamp when the pull request was last updated.</summary>
    [JsonPropertyName("updated_at")]
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>Gets the head branch reference.</summary>
    [JsonPropertyName("head")]
    public GitHubBranch Head { get; init; } = new();

    /// <summary>Gets the base branch reference.</summary>
    [JsonPropertyName("base")]
    public GitHubBranch Base { get; init; } = new();
}
