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
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web.Models;

namespace PullRequestReviewer.Web;

/// <summary>Source-generated JSON metadata for all Minimal API request and response contracts under Native AOT.</summary>
[DebuggerDisplay("WebApiJsonContext")]
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(CallerRoleKind))]
[JsonSerializable(typeof(ResolvedCaller))]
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
[JsonSerializable(typeof(RepositoryEntry))]
[JsonSerializable(typeof(List<RepositoryEntry>))]
[JsonSerializable(typeof(IReadOnlyList<RepositoryEntry>))]
[JsonSerializable(typeof(RepositoryCatalogSnapshot))]
[JsonSerializable(typeof(GitHubPullRequestSummary))]
[JsonSerializable(typeof(List<GitHubPullRequestSummary>))]
[JsonSerializable(typeof(IReadOnlyList<GitHubPullRequestSummary>))]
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
[JsonSerializable(typeof(IReadOnlyList<TunnelProviderAvailability>))]
[JsonSerializable(typeof(TunnelStatusSnapshot))]
[JsonSerializable(typeof(InviteTokenDescriptor))]
[JsonSerializable(typeof(IReadOnlyList<InviteTokenDescriptor>))]
[JsonSerializable(typeof(SecurityAuditEntry))]
[JsonSerializable(typeof(IReadOnlyList<SecurityAuditEntry>))]
[JsonSerializable(typeof(AgentEndpointDescriptor))]
[JsonSerializable(typeof(IReadOnlyList<AgentEndpointDescriptor>))]
[JsonSerializable(typeof(ServiceDiscoveryDocument))]
internal sealed partial class WebApiJsonContext : JsonSerializerContext;
