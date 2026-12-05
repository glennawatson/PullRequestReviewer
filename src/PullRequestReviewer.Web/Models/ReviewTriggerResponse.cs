// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Web.Models;

/// <summary>Response payload returned when a pull request review run is dispatched over HTTP.</summary>
/// <param name="RunId">Unique run identifier.</param>
/// <param name="Target">Dispatched pull request target.</param>
/// <param name="Agent">Selected coding agent.</param>
/// <param name="TriggeredBy">Authenticated caller label.</param>
[DebuggerDisplay("ReviewTriggerResponse: {RunId}")]
public sealed record ReviewTriggerResponse(
    string RunId,
    PullRequestTarget Target,
    AgentKind Agent,
    string TriggeredBy);
