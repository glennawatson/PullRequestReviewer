// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Catalog;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Review;
using Refit;

namespace PullRequestReviewer.Http;

/// <summary>Typed Refit client contract for agentic and programmatic callers of a local or tunneled PullRequestReviewer host.</summary>
[Headers("Accept: application/json", "User-Agent: PullRequestReviewer-AgentClient", "Authorization: Bearer")]
public interface IPullRequestReviewerApi
{
    /// <summary>Gets the machine-readable capability, allow-list and endpoint manifest for agentic callers.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The service discovery manifest.</returns>
    [Get("/api/agent/manifest")]
    [Timeout(15_000)]
    Task<ServiceDiscoveryDocument> GetAgentManifestAsync(CancellationToken cancellationToken);

    /// <summary>Searches indexed repositories with fast typeahead ranking.</summary>
    /// <param name="query">The optional search string.</param>
    /// <param name="owner">An optional owner filter.</param>
    /// <param name="limit">The maximum results to return.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The matching repositories.</returns>
    [Get("/api/repositories/search")]
    [Timeout(15_000)]
    Task<List<RepositoryEntry>> SearchRepositoriesAsync(
        [Query][AliasAs("q")] string? query,
        [Query] string? owner,
        [Query] int limit,
        CancellationToken cancellationToken);

    /// <summary>Lists open pull requests for an allowed repository.</summary>
    /// <param name="owner">The allowed owner login.</param>
    /// <param name="repo">The repository name.</param>
    /// <param name="query">An optional pull request filter.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The open pull request summaries.</returns>
    [Get("/api/repositories/{owner}/{repo}/pulls")]
    [Timeout(20_000)]
    Task<List<GitHubPullRequestSummary>> ListOpenPullRequestsAsync(
        string owner,
        string repo,
        [Query][AliasAs("q")] string? query,
        CancellationToken cancellationToken);

    /// <summary>Enqueues a verified AI review job asynchronously.</summary>
    /// <param name="request">The target repository and pull request number.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The created review job summary.</returns>
    [Post("/api/reviews")]
    [Timeout(15_000)]
    Task<ReviewJobSummary> TriggerReviewAsync(
        [Body] TriggerReviewRequest request,
        CancellationToken cancellationToken);

    /// <summary>Enqueues and awaits completion of a review job in a single agentic call, returning full metadata.</summary>
    /// <param name="request">The target repository and pull request number.</param>
    /// <param name="cancellationToken">Cancels waiting for completion.</param>
    /// <returns>The completed review job summary and metadata.</returns>
    [Post("/api/agent/reviews/run")]
    [Timeout(900_000)]
    Task<ReviewJobSummary> RunReviewToCompletionAsync(
        [Body] TriggerReviewRequest request,
        CancellationToken cancellationToken);

    /// <summary>Gets the latest status and published review metadata for a job.</summary>
    /// <param name="jobId">The review job identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The review job summary.</returns>
    [Get("/api/reviews/{jobId}")]
    [Timeout(15_000)]
    Task<ReviewJobSummary> GetReviewAsync(
        string jobId,
        CancellationToken cancellationToken);

    /// <summary>Polls incremental progress events starting from <paramref name="afterIndex"/>.</summary>
    /// <param name="jobId">The review job identifier.</param>
    /// <param name="afterIndex">The zero-based cursor index.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The summary and event slice.</returns>
    [Get("/api/reviews/{jobId}/feed")]
    [Timeout(15_000)]
    Task<ReviewEventFeedSlice> GetReviewFeedAsync(
        string jobId,
        [Query] int afterIndex,
        CancellationToken cancellationToken);
}
