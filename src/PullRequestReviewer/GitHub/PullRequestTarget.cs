// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PullRequestReviewer.GitHub;

/// <summary>Identifies a specific GitHub pull request to review.</summary>
/// <param name="Owner">Repository owner or organisation.</param>
/// <param name="Repository">Repository name.</param>
/// <param name="PullNumber">Pull request number.</param>
[DebuggerDisplay("PullRequestTarget: {Owner}/{Repository}#{PullNumber}")]
public sealed record PullRequestTarget(string Owner, string Repository, int PullNumber)
{
    /// <summary>Maximum allowed length of a GitHub owner or repository name segment.</summary>
    private const int MaxSegmentLength = 100;

    /// <summary>Gets the <c>owner/repo</c> slug.</summary>
    public string RepoSlug => $"{Owner}/{Repository}";

    /// <summary>Gets the browser URL of the pull request on GitHub.</summary>
    public string HtmlUrl => string.Create(CultureInfo.InvariantCulture, $"https://github.com/{Owner}/{Repository}/pull/{PullNumber}");

    /// <summary>Checks whether <paramref name="segment"/> is a safe GitHub owner or repository identifier with no path traversal or CLI flag prefix.</summary>
    /// <param name="segment">Candidate owner or repository name.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool IsValidSegment([NotNullWhen(true)] string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment.Length > MaxSegmentLength)
        {
            return false;
        }

        return segment[0] is not ('.' or '-')
            && !segment.Contains("..", StringComparison.Ordinal)
            && HasOnlyAllowedCharacters(segment);
    }

    /// <summary>Validates <see cref="Owner"/>, <see cref="Repository"/>, and <see cref="PullNumber"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <see cref="Owner"/> or <see cref="Repository"/> contains unsafe characters.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <see cref="PullNumber"/> is not positive.</exception>
    public void EnsureValid()
    {
        if (!IsValidSegment(Owner))
        {
            throw new ArgumentException("Invalid GitHub owner identifier.", nameof(Owner));
        }

        if (!IsValidSegment(Repository))
        {
            throw new ArgumentException("Invalid GitHub repository identifier.", nameof(Repository));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(PullNumber);
    }

    /// <summary>Checks whether <paramref name="value"/> contains only ASCII letters, digits, hyphens, underscores, and dots.</summary>
    /// <param name="value">Non-empty segment string.</param>
    /// <returns><see langword="true"/> when every character is permitted; otherwise <see langword="false"/>.</returns>
    private static bool HasOnlyAllowedCharacters(string value)
    {
        foreach (var ch in value)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
