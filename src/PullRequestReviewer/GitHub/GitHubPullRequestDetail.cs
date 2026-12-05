// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents full metadata for a single pull request.</summary>
[DebuggerDisplay("GitHubPullRequestDetail: #{Number} {Title}")]
public sealed record GitHubPullRequestDetail
{
    /// <summary>Gets the pull request number.</summary>
    [JsonPropertyName("number")]
    public int Number { get; init; }

    /// <summary>Gets the pull request title.</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the pull request Markdown description body.</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }

    /// <summary>Gets the pull request state.</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the pull request is a draft.</summary>
    [JsonPropertyName("draft")]
    public bool IsDraft { get; init; }

    /// <summary>Gets the pull request author.</summary>
    [JsonPropertyName("user")]
    public GitHubUser User { get; init; } = new();

    /// <summary>Gets the browser URL of the pull request.</summary>
    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; init; } = string.Empty;

    /// <summary>Gets the labels applied to the pull request.</summary>
    [JsonPropertyName("labels")]
    public List<GitHubLabel> Labels { get; init; } = [];

    /// <summary>Gets the head branch reference.</summary>
    [JsonPropertyName("head")]
    public GitHubBranchRef Head { get; init; } = new();

    /// <summary>Gets the base branch reference.</summary>
    [JsonPropertyName("base")]
    public GitHubBranchRef Base { get; init; } = new();

    /// <summary>Gets the total lines added.</summary>
    [JsonPropertyName("additions")]
    public int Additions { get; init; }

    /// <summary>Gets the total lines deleted.</summary>
    [JsonPropertyName("deletions")]
    public int Deletions { get; init; }

    /// <summary>Gets the number of files modified.</summary>
    [JsonPropertyName("changed_files")]
    public int ChangedFiles { get; init; }
}
