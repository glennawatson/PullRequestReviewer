// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Refit;

namespace PullRequestReviewer.Security;

/// <summary>Refit client contract for exchanging GitHub OAuth authorization codes.</summary>
[Headers("Accept: application/json", "User-Agent: PullRequestReviewer")]
public interface IGitHubOAuthApi
{
    /// <summary>Exchanges an OAuth authorization code and PKCE verifier for a GitHub user access token.</summary>
    /// <param name="clientId">The GitHub OAuth application client ID.</param>
    /// <param name="clientSecret">The GitHub OAuth application client secret.</param>
    /// <param name="code">The temporary authorization code returned by GitHub.</param>
    /// <param name="redirectUri">The callback redirect URI.</param>
    /// <param name="codeVerifier">The PKCE S256 code verifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The OAuth token exchange response.</returns>
    [Post("/login/oauth/access_token")]
    [Timeout(15_000)]
    Task<GitHubOAuthTokenResponse> ExchangeCodeAsync(
        [Query][AliasAs("client_id")] string clientId,
        [Query][AliasAs("client_secret")] string clientSecret,
        [Query] string code,
        [Query][AliasAs("redirect_uri")] string redirectUri,
        [Query][AliasAs("code_verifier")] string codeVerifier,
        CancellationToken cancellationToken);
}
