// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Client.Models;

/// <summary>Holds any one-time owner or guest token extracted from a browser URL fragment alongside the sanitized URL.</summary>
/// <param name="OwnerToken">Extracted <c>#owner=</c> bootstrap token, if present.</param>
/// <param name="InviteToken">Extracted <c>#invite=</c> single-use guest invitation token, if present.</param>
/// <param name="CleanedUri">The URI with sensitive fragment parameters removed.</param>
[DebuggerDisplay("FragmentCredentials: HasOwner={OwnerToken != null}, HasInvite={InviteToken != null}")]
public sealed record FragmentCredentials(
    string? OwnerToken,
    string? InviteToken,
    string CleanedUri);
