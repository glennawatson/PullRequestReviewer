// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Refit;

namespace PullRequestReviewer.GitHub;

/// <summary>Refit client contract for the GitHub REST API v3 using built-in link-header paging and bearer token resolution.</summary>
[Headers(
    "Accept: application/vnd.github+json",
    "User-Agent: PullRequestReviewer",
    "X-GitHub-Api-Version: 2022-11-28",
    "Authorization: Bearer")]
public interface IGitHubApi
{
    /// <summary>Streams repositories belonging to a GitHub organisation across <c>Link</c> pages.</summary>
    /// <param name="organisation">The organisation login.</param>
    /// <param name="perPage">The page size (up to 100).</param>
    /// <param name="sort">The sort field, such as <c>pushed</c>.</param>
    /// <returns>A lazy paged sequence of organisation repositories.</returns>
    [Get("/orgs/{organisation}/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListOrganisationRepositories(
        string organisation,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Streams public repositories belonging to a personal GitHub user account across <c>Link</c> pages.</summary>
    /// <param name="username">The GitHub user login.</param>
    /// <param name="perPage">The page size (up to 100).</param>
    /// <param name="sort">The sort field, such as <c>pushed</c>.</param>
    /// <returns>A lazy paged sequence of user repositories.</returns>
    [Get("/users/{username}/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListUserRepositories(
        string username,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Streams repositories accessible to the authenticated token holder across <c>Link</c> pages.</summary>
    /// <param name="affiliation">Comma-separated affiliations such as <c>owner,organization_member</c>.</param>
    /// <param name="perPage">The page size (up to 100).</param>
    /// <param name="sort">The sort field, such as <c>pushed</c>.</param>
    /// <returns>A lazy paged sequence of accessible repositories.</returns>
    [Get("/user/repos")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> ListAuthenticatedRepositories(
        [AliasAs("affiliation")] string affiliation,
        [AliasAs("per_page")] int perPage,
        [AliasAs("sort")] string sort);

    /// <summary>Lists pull requests for a repository.</summary>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repo">The repository name.</param>
    /// <param name="state">The pull request state filter (<c>open</c>, <c>closed</c>, <c>all</c>).</param>
    /// <param name="perPage">The page size (up to 100).</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The matching pull requests.</returns>
    [Get("/repos/{owner}/{repo}/pulls")]
    [Timeout(30_000)]
    Task<List<GitHubPullRequestSummary>> ListPullRequestsAsync(
        string owner,
        string repo,
        [AliasAs("state")] string state,
        [AliasAs("per_page")] int perPage,
        CancellationToken cancellationToken);

    /// <summary>Gets full details for a single pull request.</summary>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repo">The repository name.</param>
    /// <param name="pullNumber">The pull request number.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The pull request detail.</returns>
    [Get("/repos/{owner}/{repo}/pulls/{pullNumber}")]
    [Timeout(30_000)]
    Task<GitHubPullRequestDetail> GetPullRequestAsync(
        string owner,
        string repo,
        int pullNumber,
        CancellationToken cancellationToken);

    /// <summary>Streams the files changed by a pull request across <c>Link</c> pages.</summary>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repo">The repository name.</param>
    /// <param name="pullNumber">The pull request number.</param>
    /// <param name="perPage">The page size (up to 100).</param>
    /// <returns>A lazy paged sequence of changed pull request files.</returns>
    [Get("/repos/{owner}/{repo}/pulls/{pullNumber}/files")]
    [Timeout(30_000)]
    [Paged(NextHeader = "Link", SameOrigin = true)]
    PagedEnumerable<ApiResponse<List<GitHubPullRequestFile>>, GitHubPullRequestFile> ListPullRequestFiles(
        string owner,
        string repo,
        int pullNumber,
        [AliasAs("per_page")] int perPage);
}
