// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Http;

/// <summary>Self-describing capability and allow-list manifest returned to external agentic clients.</summary>
/// <param name="ServiceName">The service identifier.</param>
/// <param name="CallerRole">Whether the caller authenticated as <c>owner</c> or <c>guest</c>.</param>
/// <param name="CallerLabel">The authenticated caller label.</param>
/// <param name="ScopedRepository">Optional <c>owner/repo</c> restriction for this caller.</param>
/// <param name="AllowedOrganisations">Organisations configured on this host.</param>
/// <param name="AllowedPersonalOwners">Personal GitHub accounts configured on this host.</param>
/// <param name="AgentBackend">The active local CLI coding agent executing reviews.</param>
/// <param name="AutoPublishVerifiedReviews">Whether verified reviews publish immediately to GitHub.</param>
/// <param name="SupportsServerSentEvents">Whether the active transport streams SSE without buffering.</param>
/// <param name="Endpoints">Machine-readable list of API endpoints available to agentic callers.</param>
[DebuggerDisplay("ServiceDiscoveryDocument: Role={CallerRole}, Agent={AgentBackend}")]
public sealed record ServiceDiscoveryDocument(
    string ServiceName,
    string CallerRole,
    string CallerLabel,
    string? ScopedRepository,
    IReadOnlyList<string> AllowedOrganisations,
    IReadOnlyList<string> AllowedPersonalOwners,
    AgentKind AgentBackend,
    bool AutoPublishVerifiedReviews,
    bool SupportsServerSentEvents,
    IReadOnlyList<AgentEndpointDescriptor> Endpoints);
