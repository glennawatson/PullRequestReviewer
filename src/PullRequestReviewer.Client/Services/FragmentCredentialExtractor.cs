// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Client.Models;

namespace PullRequestReviewer.Client.Services;

/// <summary>Extracts <c>#owner=</c> and <c>#invite=</c> credentials from browser URLs without sending secrets in HTTP request lines.</summary>
public static class FragmentCredentialExtractor
{
    /// <summary>Parses credentials from the hash fragment of <paramref name="rawUri"/> and returns a scrubbed URI.</summary>
    /// <param name="rawUri">The full browser URI.</param>
    /// <returns>The extracted credentials and sanitized URI.</returns>
    public static FragmentCredentials Extract(string rawUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawUri);

        var hashIndex = rawUri.IndexOf('#', StringComparison.Ordinal);
        if (hashIndex < 0 || hashIndex == rawUri.Length - 1)
        {
            return new(null, null, hashIndex >= 0 ? rawUri[..hashIndex] : rawUri);
        }

        var baseUri = rawUri[..hashIndex];
        var fragment = rawUri[(hashIndex + 1)..];
        string? ownerToken = null;
        string? inviteToken = null;

        foreach (var segment in fragment.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equalsIndex = segment.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex <= 0 || equalsIndex == segment.Length - 1)
            {
                continue;
            }

            var key = segment[..equalsIndex];
            var value = Uri.UnescapeDataString(segment[(equalsIndex + 1)..]).Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (string.Equals(key, "owner", StringComparison.OrdinalIgnoreCase))
            {
                ownerToken = value;
            }
            else if (string.Equals(key, "invite", StringComparison.OrdinalIgnoreCase))
            {
                inviteToken = value;
            }
        }

        return new(ownerToken, inviteToken, baseUri);
    }
}
