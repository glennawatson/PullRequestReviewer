// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.RegularExpressions;

namespace PullRequestReviewer.Security;

/// <summary>Locates tunnel executables across Windows, Linux and macOS and extracts announced HTTPS tunnel URLs.</summary>
public static partial class TunnelExecutableLocator
{
    /// <summary>Characters trimmed from the tail of extracted URLs.</summary>
    private static readonly char[] TrailingPunctuation = ['.', ',', ';', ')', ']', '"', '\''];

    /// <summary>Resolves an executable name or path across PATH and standard Windows/Linux install locations.</summary>
    /// <param name="configuredExecutable">The configured executable name or path.</param>
    /// <param name="windowsCandidateSubpaths">Well-known Windows installation subpaths relative to system folders.</param>
    /// <returns>The full path to the binary when found; otherwise, <see langword="null"/>.</returns>
    public static string? TryResolveExecutable(string configuredExecutable, ReadOnlySpan<string> windowsCandidateSubpaths)
    {
        if (string.IsNullOrWhiteSpace(configuredExecutable))
        {
            return null;
        }

        var trimmed = configuredExecutable.Trim();
        if (IsExplicitPath(trimmed))
        {
            return File.Exists(trimmed) ? Path.GetFullPath(trimmed) : null;
        }

        var binaryFileName = OperatingSystem.IsWindows() && !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? $"{trimmed}.exe"
            : trimmed;

        return SearchPathEnvironment(binaryFileName)
            ?? (OperatingSystem.IsWindows()
                ? SearchWindowsFolders(windowsCandidateSubpaths)
                : SearchUnixFolders(binaryFileName));
    }

    /// <summary>Extracts a public HTTPS tunnel URL emitted by <c>cloudflared</c>, <c>devtunnel</c>, <c>tailscale</c> or <c>frpc</c>.</summary>
    /// <param name="outputLine">A single output line from a tunnel binary.</param>
    /// <returns>The discovered HTTPS URL, or <see langword="null"/> when none appears on the line.</returns>
    public static string? TryExtractPublicHttpsUrl(string? outputLine)
    {
        if (string.IsNullOrWhiteSpace(outputLine))
        {
            return null;
        }

        var match = HttpsUrlRegex().Match(outputLine);
        if (!match.Success)
        {
            return null;
        }

        var url = match.Value.TrimEnd(TrailingPunctuation);
        return IsDocumentationUrl(url) ? null : url;
    }

    /// <summary>Checks whether <paramref name="candidate"/> contains directory separators or a root.</summary>
    /// <param name="candidate">Input candidate value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsExplicitPath(string candidate) =>
        Path.IsPathRooted(candidate)
        || candidate.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || candidate.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Searches entries in the <c>PATH</c> environment variable.</summary>
    /// <param name="binaryFileName">Input binary file name value.</param>
    /// <returns>Computed result value.</returns>
    private static string? SearchPathEnvironment(string binaryFileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), binaryFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Searches standard Windows Program Files, WinGet, Scoop and System32 directories.</summary>
    /// <param name="windowsCandidateSubpaths">Input windows candidate subpaths value.</param>
    /// <returns>Computed result value.</returns>
    private static string? SearchWindowsFolders(ReadOnlySpan<string> windowsCandidateSubpaths)
    {
        string?[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
        ];

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            foreach (var subpath in windowsCandidateSubpaths)
            {
                var candidate = Path.Combine(root, subpath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Searches standard Linux and macOS binary folders including <c>~/.local/bin</c>.</summary>
    /// <param name="binaryFileName">Input binary file name value.</param>
    /// <returns>Computed result value.</returns>
    private static string? SearchUnixFolders(string binaryFileName)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localBin = string.IsNullOrWhiteSpace(userProfile) ? null : Path.Combine(userProfile, ".local", "bin", binaryFileName);
        if (localBin is not null && File.Exists(localBin))
        {
            return localBin;
        }

        foreach (var unixDir in new[] { "/usr/bin", "/usr/local/bin", "/opt/homebrew/bin", "/snap/bin" })
        {
            var candidate = Path.Combine(unixDir, binaryFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Filters out documentation or terms-of-service links printed by tunnel CLIs during startup.</summary>
    /// <param name="url">Input url value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsDocumentationUrl(string url) =>
        url.Contains("cloudflare.com/website-terms", StringComparison.OrdinalIgnoreCase)
        || url.Contains("developers.cloudflare.com", StringComparison.OrdinalIgnoreCase)
        || url.Contains("tailscale.com/kb", StringComparison.OrdinalIgnoreCase)
        || url.Contains("aka.ms/", StringComparison.OrdinalIgnoreCase)
        || url.Contains("learn.microsoft.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Matches HTTPS tunnel URLs emitted by supported tunnel providers.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(@"https://[A-Za-z0-9.\-]+(?::[0-9]+)?(?:/[^\s""'<>]*)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpsUrlRegex();
}
