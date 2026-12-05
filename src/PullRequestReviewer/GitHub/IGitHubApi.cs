// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Refit;

namespace PullRequestReviewer.GitHub;

/// <summary>Refit client contract for listing GitHub repositories and open pull requests.</summary>
[Headers(
    "Accept: application/vnd.github+json",
    "User-Agent: PullRequestReviewer",
    "X-GitHub-Api-Version: 2022-11-28",
    "Authorization: Bearer")]
public interface IGitHubApi
{
    /// <summary>Streams repositories in a GitHub organisation across <c>Link</c> pages.</summary>
    /// <param name="org">Organisation login.</param>
    /// <param name="perPage">Page size (up to 100).</param>
    /// <param name="sort">Sort field such as <c>pushed</c>.</param>
    /// <returns>Paged sequence of organisation repositories.</returns>
    [Get("/orgs/{org}/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListOrgRepositories(
        string org,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Streams public repositories owned by a personal GitHub account across <c>Link</c> pages.</summary>
    /// <param name="username">GitHub username.</param>
    /// <param name="perPage">Page size (up to 100).</param>
    /// <param name="sort">Sort field such as <c>pushed</c>.</param>
    /// <returns>Paged sequence of user repositories.</returns>
    [Get("/users/{username}/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListUserRepositories(
        string username,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Streams repositories accessible to the authenticated GitHub user across <c>Link</c> pages.</summary>
    /// <param name="affiliation">Comma-separated affiliations.</param>
    /// <param name="perPage">Page size (up to 100).</param>
    /// <param name="sort">Sort field such as <c>pushed</c>.</param>
    /// <returns>Paged sequence of accessible repositories.</returns>
    [Get("/user/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListAuthenticatedRepositories(
        [AliasAs("affiliation")] string affiliation,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Gets one repository.</summary>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Repository details.</returns>
    [Get("/repos/{owner}/{repo}")]
    [Timeout(30_000)]
    Task<GitHubRepository> GetRepositoryAsync(
        string owner,
        string repo,
        CancellationToken cancellationToken);

    /// <summary>Lists pull requests for <paramref name="owner"/>/<paramref name="repo"/>.</summary>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="state">State filter (<c>open</c>, <c>closed</c>, <c>all</c>).</param>
    /// <param name="perPage">Page size (up to 100).</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Matching pull requests.</returns>
    [Get("/repos/{owner}/{repo}/pulls")]
    [Timeout(30_000)]
    Task<List<GitHubPullRequest>> ListPullRequestsAsync(
        string owner,
        string repo,
        [AliasAs("state")] string state,
        [AliasAs("per_page")] int perPage,
        CancellationToken cancellationToken);
}
