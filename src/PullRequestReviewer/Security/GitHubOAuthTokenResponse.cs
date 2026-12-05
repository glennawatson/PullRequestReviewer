// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.Security;

/// <summary>Represents the JSON response from GitHub's OAuth access token endpoint.</summary>
[DebuggerDisplay("GitHubOAuthTokenResponse: Scope={Scope}, Error={Error}")]
public sealed record GitHubOAuthTokenResponse
{
    /// <summary>Gets the OAuth bearer access token when successful.</summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>Gets the granted OAuth scopes.</summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    /// <summary>Gets the error code when token exchange failed.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }

    /// <summary>Gets the human-readable error description when token exchange failed.</summary>
    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; init; }
}
