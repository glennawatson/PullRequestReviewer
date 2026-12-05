// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Tests;

/// <summary>In-memory <see cref="IReviewerUiApi"/> test double supporting <see cref="StudioViewModelTests"/>.</summary>
internal sealed class FakeReviewerUiApi : IReviewerUiApi
{
    /// <summary>Sample allowed personal owner login.</summary>
    private const string SampleOwner = "glennawatson";

    /// <summary>Tracks whether the local owner session has been established.</summary>
    private bool _ownerAuthenticated;

    /// <summary>Gets the most recently saved reviewer configuration.</summary>
    public ReviewerOptions? SavedOptions { get; private set; }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<AuthStatusResponse> GetAuthStatusAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new AuthStatusResponse(
            _ownerAuthenticated ? CallerRoleKind.Owner : CallerRoleKind.Anonymous,
            _ownerAuthenticated ? "local-owner" : "anonymous",
            ScopedRepository: null,
            ExpiresAt: null,
            IsDirectLocalConnection: true,
            RemoteAccessEnabled: false,
            GuestAuthMode.InviteToken,
            GitHubOAuthConfigured: false,
            SupportsServerSentEvents: true,
            [SampleOwner],
            []));

    /// <inheritdoc />
    public Task EstablishOwnerSessionAsync(TokenExchangeRequest body, CancellationToken cancellationToken)
    {
        _ownerAuthenticated = string.Equals(body.Token, "pro_local_secret", StringComparison.Ordinal);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RedeemGuestInviteAsync(TokenExchangeRequest body, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task LogoutAsync(CancellationToken cancellationToken)
    {
        _ownerAuthenticated = false;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<ServiceDiscoveryDocument> GetAgentManifestAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ServiceDiscoveryDocument(
            "PullRequestReviewer",
            "owner",
            "local-owner",
            ScopedRepository: null,
            [SampleOwner],
            [],
            AgentKind.ClaudeCode,
            AutoPublishVerifiedReviews: true,
            SupportsServerSentEvents: true,
            []));

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<List<RepositoryEntry>> SearchRepositoriesAsync(
        string? query,
        string? owner,
        int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<List<RepositoryEntry>>(
        [
            new(
                SampleOwner,
                "HyperPDFLibrary",
                "glennawatson/HyperPDFLibrary",
                RepositorySourceKind.Personal,
                "Managed PDF library",
                "main",
                IsPrivate: false,
                "https://github.com/glennawatson/HyperPDFLibrary",
                DateTimeOffset.UnixEpoch),
        ]);

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<RepositoryCatalogSnapshot> SyncRepositoriesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new RepositoryCatalogSnapshot([], IsSyncing: false, DateTimeOffset.UnixEpoch, LastError: null));

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<List<GitHubPullRequestSummary>> ListOpenPullRequestsAsync(
        string owner,
        string repo,
        string? query,
        CancellationToken cancellationToken) =>
        Task.FromResult<List<GitHubPullRequestSummary>>([]);

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<List<ReviewJobSummary>> ListReviewsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<List<ReviewJobSummary>>([]);

    /// <inheritdoc />
    public Task<ReviewJobSummary> EnqueueReviewAsync(TriggerReviewRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public Task<ReviewJobSummary> GetReviewAsync(string jobId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public Task<ReviewEventFeedSlice> GetReviewFeedAsync(string jobId, int afterIndex, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public Task<ReviewJobSummary> ApproveReviewAsync(string jobId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task CancelReviewAsync(string jobId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<AdminDashboardResponse> GetAdminDashboardAsync(CancellationToken cancellationToken)
    {
        var opts = SavedOptions ?? new ReviewerOptions { AllowedPersonalOwners = [SampleOwner] };
        var tunnel = new TunnelStatusSnapshot(
            TunnelRunState.Stopped,
            TunnelProviderKind.External,
            PublicUrl: null,
            SupportsServerSentEvents: true,
            StartedAt: null,
            AutoClosesAt: null,
            LastMessage: "Idle");

        return Task.FromResult(new AdminDashboardResponse(
            opts,
            "/tmp/owner-settings.json",
            "http://127.0.0.1:5179",
            "http://127.0.0.1:5180",
            tunnel,
            [],
            [],
            []));
    }

    /// <inheritdoc />
    public Task<ReviewerOptions> SaveAdminSettingsAsync(ReviewerOptions options, CancellationToken cancellationToken)
    {
        SavedOptions = options;
        return Task.FromResult(options);
    }

    /// <inheritdoc />
    public Task<ShareTunnelResponse> ShareServiceAsync(ShareTunnelRequest request, CancellationToken cancellationToken)
    {
        var tunnel = new TunnelStatusSnapshot(
            TunnelRunState.Active,
            request.Provider ?? TunnelProviderKind.External,
            request.PublicBaseUrl,
            SupportsServerSentEvents: true,
            DateTimeOffset.UnixEpoch,
            AutoClosesAt: null,
            LastMessage: "Active");

        return Task.FromResult(new ShareTunnelResponse(
            tunnel,
            InviteDescriptor: null,
            "prr_test_token_123",
            $"{request.PublicBaseUrl}/#invite=prr_test_token_123",
            "http://127.0.0.1:5180"));
    }

    /// <inheritdoc />
    public Task<TunnelStatusSnapshot> OpenTunnelAsync(ShareTunnelRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public Task<TunnelStatusSnapshot> CloseTunnelAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    public Task<TunnelStatusSnapshot> LockdownAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RevokeInviteAsync(string inviteId, CancellationToken cancellationToken) => Task.CompletedTask;
}
