// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;

namespace PullRequestReviewer.Agents;

/// <summary>Checks agent output before it is posted publicly, so a prompt-injected review cannot leak secrets.</summary>
public static class ReviewBodyGuard
{
    /// <summary>Most characters posted in one review body (GitHub allows 65,536).</summary>
    private const int MaxBodyCharsValue = 60_000;

    /// <summary>Note appended to a review that was cut to fit.</summary>
    private const string TruncationNote = "\n\n_Review truncated to fit GitHub's limit._";

    /// <summary>Fewest token characters after a prefix before the text counts as a credential.</summary>
    private const int MinTokenBodyChars = 16;

    /// <summary>Text that only appears inside credentials.</summary>
    private static readonly string[] SecretMarkers = ["PRIVATE KEY-----", "otpauth://"];

    /// <summary>Prefixes of tokens issued by GitHub, Anthropic, OpenAI, Slack, AWS, Google and this app.</summary>
    private static readonly string[] SecretTokenPrefixes =
    [
        "ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_", "sk-ant-", "sk-proj-", "xoxb-", "xoxp-", "AKIA",
        "ASIA", "AIza", "prr_", "prs_",
    ];

    /// <summary>Gets the most characters posted in one review body.</summary>
    public static int MaxBodyChars => MaxBodyCharsValue;

    /// <summary>Validates <paramref name="agentOutput"/> and wraps it with a header naming who asked for the review.</summary>
    /// <param name="agentOutput">Raw final answer printed by the agent.</param>
    /// <param name="requestedBy">Label of the person who requested the review.</param>
    /// <param name="agentName">Display name of the agent.</param>
    /// <returns>Review body ready to post.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the output is empty or contains a credential marker.</exception>
    public static string BuildPostableBody(string? agentOutput, string requestedBy, string agentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);

        var review = agentOutput?.Trim();
        if (string.IsNullOrEmpty(review))
        {
            throw new InvalidOperationException("The agent finished without printing a review, so nothing was posted.");
        }

        if (FindSecretMarker(review) is { } marker)
        {
            throw new InvalidOperationException(
                $"The review was not posted because it contains text that looks like a credential ('{marker}'). Check the run output.");
        }

        var header = string.Create(
            CultureInfo.InvariantCulture,
            $"> Automated review by {agentName} via PullRequestReviewer, requested by {StripMarkdown(requestedBy)}. It only comments and never approves.\n\n");

        var available = MaxBodyCharsValue - header.Length;
        if (review.Length > available)
        {
            review = string.Concat(review.AsSpan(0, available - TruncationNote.Length), TruncationNote);
        }

        return header + review;
    }

    /// <summary>Finds the first credential marker in <paramref name="text"/>.</summary>
    /// <param name="text">Text to scan.</param>
    /// <returns>The matched marker, or <see langword="null"/> when none is present.</returns>
    public static string? FindSecretMarker(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var marker in SecretMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
            {
                return marker;
            }
        }

        foreach (var prefix in SecretTokenPrefixes)
        {
            if (HasTokenAfterPrefix(text, prefix))
            {
                return prefix;
            }
        }

        return null;
    }

    /// <summary>Checks whether <paramref name="prefix"/> appears followed by at least <see cref="MinTokenBodyChars"/> token characters.</summary>
    /// <param name="text">Text to scan.</param>
    /// <param name="prefix">Token prefix.</param>
    /// <returns><see langword="true"/> when a token-shaped value follows the prefix.</returns>
    private static bool HasTokenAfterPrefix(string text, string prefix)
    {
        var start = 0;
        while (start < text.Length)
        {
            var index = text.IndexOf(prefix, start, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            var bodyStart = index + prefix.Length;
            var bodyLength = 0;
            while (bodyStart + bodyLength < text.Length && IsTokenChar(text[bodyStart + bodyLength]))
            {
                bodyLength++;
            }

            if (bodyLength >= MinTokenBodyChars)
            {
                return true;
            }

            start = bodyStart;
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="ch"/> can appear in a base64url or hex token.</summary>
    /// <param name="ch">Character.</param>
    /// <returns><see langword="true"/> for letters, digits, <c>-</c> and <c>_</c>.</returns>
    private static bool IsTokenChar(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_';

    /// <summary>Removes characters that could turn a label into Markdown links, mentions or formatting.</summary>
    /// <param name="label">Requester label.</param>
    /// <returns>Plain label.</returns>
    private static string StripMarkdown(string label)
    {
        var builder = new StringBuilder(label.Length);
        foreach (var ch in label.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' or '.')
            {
                _ = builder.Append(ch);
            }
        }

        return builder.Length == 0 ? "a collaborator" : builder.ToString();
    }
}
