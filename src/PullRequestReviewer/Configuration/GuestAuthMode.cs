// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Selects how remote guests authenticate with the PullRequestReviewer web application.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuestAuthMode>))]
public enum GuestAuthMode
{
    /// <summary>Guests redeem a short-lived cryptographic invitation token.</summary>
    InviteToken = 0,

    /// <summary>Guests sign in via GitHub OAuth and must match the configured GitHub user allow-list.</summary>
    GitHubOAuth = 1,

    /// <summary>Guests must redeem an invitation token or sign in as an allow-listed GitHub OAuth user.</summary>
    InviteOrGitHubOAuth = 2,

    /// <summary>Defense-in-depth: guests must both possess a valid invitation token and verify identity via GitHub OAuth.</summary>
    InviteAndGitHubOAuth = 3,
}
