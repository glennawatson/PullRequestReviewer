// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a changed file entry in a pull request.</summary>
[DebuggerDisplay("GitHubPullRequestFile: {FileName} ({Status})")]
public sealed record GitHubPullRequestFile
{
    /// <summary>Gets the repository-relative path of the file.</summary>
    [JsonPropertyName("filename")]
    public string FileName { get; init; } = string.Empty;

    /// <summary>Gets the change status (<c>added</c>, <c>modified</c>, <c>removed</c>, <c>renamed</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    /// <summary>Gets the number of added lines in this file.</summary>
    [JsonPropertyName("additions")]
    public int Additions { get; init; }

    /// <summary>Gets the number of removed lines in this file.</summary>
    [JsonPropertyName("deletions")]
    public int Deletions { get; init; }

    /// <summary>Gets the unified diff patch snippet when supplied by GitHub.</summary>
    [JsonPropertyName("patch")]
    public string? Patch { get; init; }
}
