// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Http;

namespace PullRequestReviewer.Web.Models;

/// <summary>Represents the resolved caller identity for an HTTP request.</summary>
/// <param name="Role">The privilege tier.</param>
/// <param name="Label">Display label for audit logging and UI display.</param>
/// <param name="ScopedRepository">Optional <c>owner/repo</c> restriction for guests.</param>
/// <param name="ExpiresAt">Optional session expiration timestamp for guests.</param>
/// <param name="IsDirectLocalConnection">Whether the TCP socket and headers indicate direct non-tunneled local access.</param>
[DebuggerDisplay("ResolvedCaller: {Role} ({Label})")]
internal sealed record ResolvedCaller(
    CallerRoleKind Role,
    string Label,
    string? ScopedRepository,
    DateTimeOffset? ExpiresAt,
    bool IsDirectLocalConnection);
