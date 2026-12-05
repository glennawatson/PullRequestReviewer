// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Models;

/// <summary>Owner-only administrative status snapshot.</summary>
/// <param name="AllowedOwners">Configured GitHub owners.</param>
/// <param name="AgentKind">Configured coding agent.</param>
/// <param name="Tunnel">Current tunnel sharing status.</param>
/// <param name="ActiveInvites">Count of stored invitations.</param>
[DebuggerDisplay("AdminStatusResponse: Owners={AllowedOwners.Count}, Agent={AgentKind}")]
public sealed record AdminStatusResponse(
    IReadOnlyList<string> AllowedOwners,
    AgentKind AgentKind,
    TunnelStatus Tunnel,
    int ActiveInvites);
