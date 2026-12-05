// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Records an auditable security, tunnel, invitation or review publication action.</summary>
/// <param name="Timestamp">When the event occurred in UTC.</param>
/// <param name="Actor">Identifies the actor (<c>local-owner</c>, guest label or system).</param>
/// <param name="Category">The audit category (<c>tunnel</c>, <c>invite</c>, <c>auth</c>, <c>review</c>).</param>
/// <param name="Summary">Human-readable description of the event.</param>
[DebuggerDisplay("SecurityAuditEntry: [{Category}] {Actor}: {Summary}")]
public sealed record SecurityAuditEntry(
    DateTimeOffset Timestamp,
    string Actor,
    string Category,
    string Summary);
