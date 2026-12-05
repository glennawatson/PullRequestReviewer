// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a GitHub repository returned by the REST API or indexed in the local catalog.</summary>
/// <param name="Name">Short repository name.</param>
/// <param name="FullName">Full <c>owner/name</c> repository slug.</param>
/// <param name="Owner">Repository owner.</param>
/// <param name="Description">Optional repository description.</param>
/// <param name="IsPrivate">Whether the repository is private.</param>
/// <param name="HtmlUrl">Optional browser URL of the repository.</param>
/// <param name="PushedAt">Timestamp when the repository was last pushed.</param>
/// <param name="LocalPath">Resolved local checkout directory when mapped on disk.</param>
[DebuggerDisplay("GitHubRepository: {FullName}")]
public sealed record GitHubRepository(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("full_name")] string FullName,
    [property: JsonPropertyName("owner")] GitHubUser Owner,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("private")] bool IsPrivate,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("pushed_at")] DateTimeOffset? PushedAt,
    [property: JsonIgnore] string? LocalPath);
