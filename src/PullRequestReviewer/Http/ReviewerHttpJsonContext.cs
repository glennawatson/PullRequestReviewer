// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Dependencies;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Http;

/// <summary>Source-generated JSON metadata for all Refit, UI and persisted configuration payloads, keeping Native AOT reflection-free.</summary>
[DebuggerDisplay("ReviewerHttpJsonContext")]
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(CallerRoleKind))]
[JsonSerializable(typeof(AuthStatusResponse))]
[JsonSerializable(typeof(TokenExchangeRequest))]
[JsonSerializable(typeof(ShareTunnelRequest))]
[JsonSerializable(typeof(ShareTunnelResponse))]
[JsonSerializable(typeof(AdminDashboardResponse))]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(ReviewerOptions))]
[JsonSerializable(typeof(LocalRepositoryMapping))]
[JsonSerializable(typeof(List<LocalRepositoryMapping>))]
[JsonSerializable(typeof(IReadOnlyList<LocalRepositoryMapping>))]
[JsonSerializable(typeof(AgentProfileOptions))]
[JsonSerializable(typeof(AgentSandboxOptions))]
[JsonSerializable(typeof(TunnelOptions))]
[JsonSerializable(typeof(GitHubOAuthOptions))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(GitHubUser))]
[JsonSerializable(typeof(GitHubRepository))]
[JsonSerializable(typeof(List<GitHubRepository>))]
[JsonSerializable(typeof(GitHubLabel))]
[JsonSerializable(typeof(List<GitHubLabel>))]
[JsonSerializable(typeof(GitHubBranchRef))]
[JsonSerializable(typeof(GitHubPullRequestSummary))]
[JsonSerializable(typeof(List<GitHubPullRequestSummary>))]
[JsonSerializable(typeof(IReadOnlyList<GitHubPullRequestSummary>))]
[JsonSerializable(typeof(GitHubPullRequestDetail))]
[JsonSerializable(typeof(GitHubPullRequestFile))]
[JsonSerializable(typeof(List<GitHubPullRequestFile>))]
[JsonSerializable(typeof(GitHubOAuthTokenResponse))]
[JsonSerializable(typeof(RepositoryEntry))]
[JsonSerializable(typeof(List<RepositoryEntry>))]
[JsonSerializable(typeof(IReadOnlyList<RepositoryEntry>))]
[JsonSerializable(typeof(RepositoryCatalogSnapshot))]
[JsonSerializable(typeof(DependencyChange))]
[JsonSerializable(typeof(List<DependencyChange>))]
[JsonSerializable(typeof(IReadOnlyList<DependencyChange>))]
[JsonSerializable(typeof(TriggerReviewRequest))]
[JsonSerializable(typeof(ReviewJobEvent))]
[JsonSerializable(typeof(List<ReviewJobEvent>))]
[JsonSerializable(typeof(IReadOnlyList<ReviewJobEvent>))]
[JsonSerializable(typeof(ReviewJobSummary))]
[JsonSerializable(typeof(List<ReviewJobSummary>))]
[JsonSerializable(typeof(IReadOnlyList<ReviewJobSummary>))]
[JsonSerializable(typeof(ReviewEventFeedSlice))]
[JsonSerializable(typeof(TunnelProviderAvailability))]
[JsonSerializable(typeof(List<TunnelProviderAvailability>))]
[JsonSerializable(typeof(IReadOnlyList<TunnelProviderAvailability>))]
[JsonSerializable(typeof(TunnelStatusSnapshot))]
[JsonSerializable(typeof(InviteTokenDescriptor))]
[JsonSerializable(typeof(List<InviteTokenDescriptor>))]
[JsonSerializable(typeof(IReadOnlyList<InviteTokenDescriptor>))]
[JsonSerializable(typeof(SecurityAuditEntry))]
[JsonSerializable(typeof(List<SecurityAuditEntry>))]
[JsonSerializable(typeof(IReadOnlyList<SecurityAuditEntry>))]
[JsonSerializable(typeof(AgentEndpointDescriptor))]
[JsonSerializable(typeof(List<AgentEndpointDescriptor>))]
[JsonSerializable(typeof(IReadOnlyList<AgentEndpointDescriptor>))]
[JsonSerializable(typeof(ServiceDiscoveryDocument))]
public sealed partial class ReviewerHttpJsonContext : JsonSerializerContext;
