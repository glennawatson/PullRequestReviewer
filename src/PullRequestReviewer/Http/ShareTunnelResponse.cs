// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Http;

/// <summary>Admin response returned after starting sharing or minting an invitation.</summary>
/// <param name="Tunnel">Current tunnel status snapshot.</param>
/// <param name="InviteDescriptor">Public metadata of the minted invitation, when requested.</param>
/// <param name="RawInviteToken">One-time raw bearer secret for agentic API callers.</param>
/// <param name="ShareableFragmentUrl">Browser invite link carrying the secret in the <c>#invite=</c> URL fragment.</param>
/// <param name="GuestLoopbackUrl">Local guest loopback endpoint (<c>http://127.0.0.1:5180</c>) for external tunnels.</param>
[DebuggerDisplay("ShareTunnelResponse: Url={ShareableFragmentUrl}")]
public sealed record ShareTunnelResponse(
    TunnelStatusSnapshot Tunnel,
    InviteTokenDescriptor? InviteDescriptor,
    string? RawInviteToken,
    string? ShareableFragmentUrl,
    string GuestLoopbackUrl);
