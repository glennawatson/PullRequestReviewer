// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a GitHub account login returned by the REST API.</summary>
[DebuggerDisplay("GitHubUser: {Login}")]
public sealed record GitHubUser
{
    /// <summary>Gets the account login handle.</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = string.Empty;

    /// <summary>Gets the account type, such as <c>User</c>, <c>Organization</c> or <c>Bot</c>.</summary>
    [JsonPropertyName("type")]
    public string? AccountType { get; init; }
}
