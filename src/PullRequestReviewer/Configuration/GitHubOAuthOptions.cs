// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures optional application-level GitHub OAuth sign-in and guest identity allow-lists.</summary>
[DebuggerDisplay("GitHubOAuthOptions: Mode={GuestMode}, AllowedUsers={AllowedGitHubLogins.Count}")]
public sealed record GitHubOAuthOptions
{
    /// <summary>Gets the guest authentication mode enforced on the remote interface.</summary>
    public GuestAuthMode GuestMode { get; init; } = GuestAuthMode.InviteOrGitHubOAuth;

    /// <summary>Gets the GitHub OAuth App Client ID (when application-level GitHub OAuth is enabled).</summary>
    public string? ClientId { get; init; }

    /// <summary>Gets the GitHub OAuth App Client Secret.</summary>
    public string? ClientSecret { get; init; }

    /// <summary>Gets the explicit GitHub usernames permitted to sign in as remote guests via GitHub OAuth.</summary>
    public IReadOnlyList<string> AllowedGitHubLogins { get; init; } = [];

    /// <summary>Gets a value indicating whether GitHub OAuth client credentials are configured.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}
