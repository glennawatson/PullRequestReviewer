// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a GitHub repository returned by the REST API.</summary>
[DebuggerDisplay("GitHubRepository: {FullName}")]
public sealed record GitHubRepository
{
    /// <summary>Gets the repository name without the owner prefix.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the <c>owner/name</c> identifier.</summary>
    [JsonPropertyName("full_name")]
    public string FullName { get; init; } = string.Empty;

    /// <summary>Gets the repository owner.</summary>
    [JsonPropertyName("owner")]
    public GitHubUser Owner { get; init; } = new();

    /// <summary>Gets the optional short repository description.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>Gets a value indicating whether the repository is private.</summary>
    [JsonPropertyName("private")]
    public bool IsPrivate { get; init; }

    /// <summary>Gets a value indicating whether the repository is archived.</summary>
    [JsonPropertyName("archived")]
    public bool IsArchived { get; init; }

    /// <summary>Gets the default branch name.</summary>
    [JsonPropertyName("default_branch")]
    public string DefaultBranch { get; init; } = "main";

    /// <summary>Gets the browser URL of the repository.</summary>
    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; init; } = string.Empty;

    /// <summary>Gets the timestamp of the most recent push.</summary>
    [JsonPropertyName("pushed_at")]
    public DateTimeOffset? PushedAt { get; init; }
}
