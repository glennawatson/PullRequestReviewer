// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;

namespace PullRequestReviewer.GitHub;

/// <summary>Identifies a specific GitHub pull request to review.</summary>
/// <param name="Owner">Repository owner or organisation.</param>
/// <param name="Repository">Repository name.</param>
/// <param name="PullNumber">Pull request number.</param>
[DebuggerDisplay("PullRequestTarget: {Owner}/{Repository}#{PullNumber}")]
public sealed record PullRequestTarget(string Owner, string Repository, int PullNumber)
{
    /// <summary>Gets the <c>owner/repo</c> slug.</summary>
    public string RepoSlug => $"{Owner}/{Repository}";

    /// <summary>Gets the browser URL of the pull request on GitHub.</summary>
    public string HtmlUrl => string.Create(CultureInfo.InvariantCulture, $"https://github.com/{Owner}/{Repository}/pull/{PullNumber}");
}
