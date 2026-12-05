// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Generators for text a user could type into a setting, mixing random text with pieces known to break parsers.</summary>
internal static class FuzzInputs
{
    /// <summary>Pieces that often break URL, path, option and name parsing.</summary>
    private static readonly string[] Fragments =
    [
        string.Empty, " ", "\t", "\n", "\r", "\0", "\u001b", "\u202e", "\u00a0", "-", "--", "--privileged", "--network=host", "=", "/", "//", "\\", "\\\\",
        "\\\\server\\share", "..", "../", "~", ".", ":", "C:", "C:\\", "D:", "\\\\?\\", "%2e%2e", "%00", "%20", "@", "#", "?", "&", ";", "|", "$(", "`", "'", "\"",
        "https://", "http://", "ftp://", "file://", "javascript:", "github.com", "reactiveui", "ReactiveUI", "pull", "42", "0", "-1", "2147483648", "example.com",
        "localhost", "127.0.0.1", "[::1]", "a", "Z", "_", "é", "日本",
    ];

    /// <summary>Gets text built from random characters, or from known troublesome pieces joined together.</summary>
    public static Gen<string> Text { get; } = Gen.OneOf(
        Gen.String,
        Gen.String.AlphaNumeric,
        Gen.OneOf(Fragments).Array[0, 8].Select(string.Concat));

    /// <summary>Gets a valid GitHub owner or repository name.</summary>
    public static Gen<string> GitHubName { get; } =
        Gen.Select(Gen.Char.AlphaNumeric, Gen.String[Gen.Char["abcXYZ019-_"], 0, 20], static (first, rest) => first + rest);
}
