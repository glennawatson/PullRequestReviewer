// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a GitHub user or organisation owner.</summary>
[DebuggerDisplay("GitHubUser: {Login}")]
public sealed record GitHubUser
{
    /// <summary>Gets the GitHub account login.</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = string.Empty;
}
