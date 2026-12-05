// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.GitHub;
using Refit;

namespace PullRequestReviewer.Security;

/// <summary>Refit client contract for verifying an OAuth visitor's GitHub user login.</summary>
[Headers("Accept: application/vnd.github+json", "User-Agent: PullRequestReviewer", "X-GitHub-Api-Version: 2022-11-28")]
public interface IGitHubViewerApi
{
    /// <summary>Gets the GitHub account corresponding to <paramref name="oauthToken"/>.</summary>
    /// <param name="oauthToken">The visitor's OAuth access token.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The authenticated GitHub user record.</returns>
    [Get("/user")]
    [Timeout(15_000)]
    Task<GitHubUser> GetCurrentUserAsync([Authorize("Bearer")] string oauthToken, CancellationToken cancellationToken);
}
