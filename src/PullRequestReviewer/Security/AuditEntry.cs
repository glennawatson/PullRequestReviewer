// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>One security audit record. Never holds a token, cookie or other secret.</summary>
/// <param name="Time">UTC time of the event.</param>
/// <param name="Category">Area: <c>auth</c>, <c>admin</c>, <c>review</c>, <c>tunnel</c>, <c>request</c> or <c>host</c>.</param>
/// <param name="Action">What happened, for example <c>invite.redeem</c>.</param>
/// <param name="Outcome"><c>success</c>, <c>denied</c>, <c>failure</c> or <c>info</c>.</param>
/// <param name="Actor">Who: <c>owner</c>, <c>invite:&lt;id&gt; (label)</c> or <c>anonymous</c>.</param>
/// <param name="Source">Where from: listener and the client address reported by the tunnel, which is informational only.</param>
/// <param name="Target">What it affected, for example <c>owner/repo#42</c>.</param>
/// <param name="Detail">Short extra context.</param>
[DebuggerDisplay("AuditEntry: {Action} {Outcome}")]
public sealed record AuditEntry(
    DateTimeOffset Time,
    string Category,
    string Action,
    string Outcome,
    string Actor,
    string? Source,
    string? Target,
    string? Detail);
