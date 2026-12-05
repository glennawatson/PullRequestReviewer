// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;
using Refit;

namespace PullRequestReviewer.Http;

/// <summary>Typed Refit client contract for the Blazor WebAssembly UI and local owner administration endpoints.</summary>
[Headers("Accept: application/json")]
public interface IReviewerUiApi
{
    /// <summary>Gets the current session status, guest authentication policy and configured owners.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The session authentication status.</returns>
    [Get("/api/auth/status")]
    [Timeout(15_000)]
    Task<AuthStatusResponse> GetAuthStatusAsync(CancellationToken cancellationToken);

    /// <summary>Exchanges the local owner bootstrap token for an HttpOnly session cookie.</summary>
    /// <param name="body">The owner bootstrap token payload.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous request.</returns>
    [Post("/api/auth/owner-session")]
    [Timeout(15_000)]
    Task EstablishOwnerSessionAsync(
        [Body] TokenExchangeRequest body,
        CancellationToken cancellationToken);

    /// <summary>Redeems a single-use guest invitation token into an HttpOnly session cookie.</summary>
    /// <param name="body">The guest invitation token payload.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous request.</returns>
    [Post("/api/auth/redeem")]
    [Timeout(15_000)]
    Task RedeemGuestInviteAsync(
        [Body] TokenExchangeRequest body,
        CancellationToken cancellationToken);

    /// <summary>Clears active browser session cookies.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous request.</returns>
    [Post("/api/auth/logout")]
    [Timeout(15_000)]
    Task LogoutAsync(CancellationToken cancellationToken);

    /// <summary>Gets the self-describing manifest for agentic callers.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The service discovery manifest.</returns>
    [Get("/api/agent/manifest")]
    [Timeout(15_000)]
    Task<ServiceDiscoveryDocument> GetAgentManifestAsync(CancellationToken cancellationToken);

    /// <summary>Searches indexed repositories with fast typeahead ranking.</summary>
    /// <param name="query">Optional search text.</param>
    /// <param name="owner">Optional owner filter.</param>
    /// <param name="limit">Maximum results to return.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Ranked matching repositories.</returns>
    [Get("/api/repositories/search")]
    [Timeout(15_000)]
    Task<List<RepositoryEntry>> SearchRepositoriesAsync(
        [Query][AliasAs("q")] string? query,
        [Query] string? owner,
        [Query] int limit,
        CancellationToken cancellationToken);

    /// <summary>Triggers an on-demand GitHub repository catalog synchronization.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The updated catalog snapshot.</returns>
    [Post("/api/repositories/sync")]
    [Timeout(60_000)]
    Task<RepositoryCatalogSnapshot> SyncRepositoriesAsync(CancellationToken cancellationToken);

    /// <summary>Lists open pull requests for an allowed repository.</summary>
    /// <param name="owner">Repository owner login.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="query">Optional pull request filter.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Open pull request summaries.</returns>
    [Get("/api/repositories/{owner}/{repo}/pulls")]
    [Timeout(20_000)]
    Task<List<GitHubPullRequestSummary>> ListOpenPullRequestsAsync(
        string owner,
        string repo,
        [Query][AliasAs("q")] string? query,
        CancellationToken cancellationToken);

    /// <summary>Lists recent review jobs visible to the caller.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Recent review job summaries.</returns>
    [Get("/api/reviews")]
    [Timeout(15_000)]
    Task<List<ReviewJobSummary>> ListReviewsAsync(CancellationToken cancellationToken);

    /// <summary>Enqueues an asynchronous verified pull request review job.</summary>
    /// <param name="request">Target repository and pull request details.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The created review job summary.</returns>
    [Post("/api/reviews")]
    [Timeout(15_000)]
    Task<ReviewJobSummary> EnqueueReviewAsync(
        [Body] TriggerReviewRequest request,
        CancellationToken cancellationToken);

    /// <summary>Gets the current summary for a review job.</summary>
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
    /// <param name="afterIndex">Zero-based cursor index.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Summary and incremental events.</returns>
    [Get("/api/reviews/{jobId}/feed")]
    [Timeout(15_000)]
    Task<ReviewEventFeedSlice> GetReviewFeedAsync(
        string jobId,
        [Query] int afterIndex,
        CancellationToken cancellationToken);

    /// <summary>Approves and publishes a review held for owner approval.</summary>
    /// <param name="jobId">The review job identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The published review summary.</returns>
    [Post("/api/reviews/{jobId}/approve")]
    [Timeout(60_000)]
    Task<ReviewJobSummary> ApproveReviewAsync(
        string jobId,
        CancellationToken cancellationToken);

    /// <summary>Cancels an active review job.</summary>
    /// <param name="jobId">The review job identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous request.</returns>
    [Post("/api/reviews/{jobId}/cancel")]
    [Timeout(15_000)]
    Task CancelReviewAsync(
        string jobId,
        CancellationToken cancellationToken);

    /// <summary>Gets the administrative dashboard state for the local owner.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Full administrative configuration, providers, invites and audit log.</returns>
    [Get("/api/admin/dashboard")]
    [Timeout(15_000)]
    Task<AdminDashboardResponse> GetAdminDashboardAsync(CancellationToken cancellationToken);

    /// <summary>Saves and hot-reloads administrative settings.</summary>
    /// <param name="options">Updated reviewer configuration.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Saved redacted configuration.</returns>
    [Put("/api/admin/settings")]
    [Timeout(20_000)]
    Task<ReviewerOptions> SaveAdminSettingsAsync(
        [Body] ReviewerOptions options,
        CancellationToken cancellationToken);

    /// <summary>Starts sharing on the guest loopback port and mints an expiring fragment invitation.</summary>
    /// <param name="request">Tunnel provider and invitation parameters.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Tunnel status and minted invitation link.</returns>
    [Post("/api/admin/share")]
    [Timeout(45_000)]
    Task<ShareTunnelResponse> ShareServiceAsync(
        [Body] ShareTunnelRequest request,
        CancellationToken cancellationToken);

    /// <summary>Opens a tunnel provider without minting a new invitation.</summary>
    /// <param name="request">Tunnel provider parameters.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Active tunnel status snapshot.</returns>
    [Post("/api/admin/tunnel/open")]
    [Timeout(45_000)]
    Task<TunnelStatusSnapshot> OpenTunnelAsync(
        [Body] ShareTunnelRequest request,
        CancellationToken cancellationToken);

    /// <summary>Closes the active tunnel without revoking invitations.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Stopped tunnel status snapshot.</returns>
    [Post("/api/admin/tunnel/close")]
    [Timeout(20_000)]
    Task<TunnelStatusSnapshot> CloseTunnelAsync(CancellationToken cancellationToken);

    /// <summary>Executes emergency lockdown: stops any tunnel and revokes all guest invitations and sessions.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Locked-down tunnel status snapshot.</returns>
    [Post("/api/admin/lockdown")]
    [Timeout(20_000)]
    Task<TunnelStatusSnapshot> LockdownAsync(CancellationToken cancellationToken);

    /// <summary>Revokes a single guest invitation and any sessions derived from it.</summary>
    /// <param name="inviteId">Invitation identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous request.</returns>
    [Delete("/api/admin/invites/{inviteId}")]
    [Timeout(15_000)]
    Task RevokeInviteAsync(
        string inviteId,
        CancellationToken cancellationToken);
}
