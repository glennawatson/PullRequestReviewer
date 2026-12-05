// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;

namespace PullRequestReviewer.Execution;

/// <summary>Parses text that should be an <c>http://</c> or <c>https://</c> address.</summary>
public static class WebUriParser
{
    /// <summary>Parses <paramref name="text"/> as an absolute address when it starts with <c>http://</c> or <c>https://</c>.</summary>
    /// <param name="text">Text to parse.</param>
    /// <param name="uri">Parsed address when valid.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> is a web address.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;

        // Checking the scheme first keeps other text away from Uri.TryCreate, which on .NET 10 throws instead of
        // returning false for some UNC-style text such as "\\" + U+202E + "\\~".
        return text is not null
            && (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && Uri.TryCreate(text, UriKind.Absolute, out uri);
    }
}
