// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace PullRequestReviewer.Agents;

/// <summary>Static helper building the prompt that instructs an agent to review a pull request and submit it via <c>gh pr review</c>.</summary>
public static class ReviewPromptHelpers
{
    /// <summary>Builds the direct review instruction for <paramref name="owner"/>/<paramref name="repo"/>#<paramref name="pullNumber"/>.</summary>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="pullNumber">Pull request number.</param>
    /// <returns>Prompt text passed to the coding CLI agent.</returns>
    public static string BuildReviewPrompt(string owner, string repo, int pullNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repo);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pullNumber);

        var slug = $"{owner.Trim()}/{repo.Trim()}";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"""
            Review GitHub pull request {slug}#{pullNumber} checked out in the current directory.
            Inspect the changes and run builds, tests or any local development tools you need.
            When your review is complete, post it on GitHub with `gh pr review {pullNumber} --repo {slug}`:
            - If the pull request is clean and ready to merge, approve it with `--approve --body "<concise summary>"`.
            - Otherwise leave review feedback with `--comment --body "<findings>"` (or `--request-changes --body "<issues>"` when changes are needed).
            """);
    }
}
