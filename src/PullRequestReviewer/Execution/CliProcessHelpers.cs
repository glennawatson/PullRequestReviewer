// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Execution;

/// <summary>Static helper methods for resolving CLI binaries, building argument lists and scanning announced HTTPS URLs.</summary>
public static class CliProcessHelpers
{
    /// <summary>HTTPS URL scheme prefix.</summary>
    private const string HttpsPrefix = "https://";

    /// <summary>Punctuation trimmed from the end of announced URLs in log lines.</summary>
    private static readonly char[] TrailingPunctuation = ['.', ',', ';', ')', ']', '"', '\'', '>'];

    /// <summary>Resolves an explicit executable path or searches <c>PATH</c> and common OS binary directories.</summary>
    /// <param name="explicitExecutable">Optional explicit executable path or command override.</param>
    /// <param name="defaultCommand">Default command name when <paramref name="explicitExecutable"/> is blank.</param>
    /// <returns>Resolved executable path when found on disk; otherwise <see langword="null"/>.</returns>
    public static string? FindExecutable(string? explicitExecutable, string defaultCommand)
    {
        var raw = !string.IsNullOrWhiteSpace(explicitExecutable) ? explicitExecutable.Trim() : defaultCommand;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (IsPathWithDirectory(raw))
        {
            return File.Exists(raw) ? Path.GetFullPath(raw) : null;
        }

        var fileName = OperatingSystem.IsWindows() && !raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? $"{raw}.exe"
            : raw;

        return SearchPathVariable(fileName) ?? SearchCommonDirectories(fileName);
    }

    /// <summary>Returns the trimmed explicit executable override when set, or <paramref name="defaultCommand"/>.</summary>
    /// <param name="explicitExecutable">Optional explicit executable override.</param>
    /// <param name="defaultCommand">Fallback command name.</param>
    /// <returns>Command string to pass to <see cref="ProcessSpec"/>.</returns>
    public static string ChooseCommand(string? explicitExecutable, string defaultCommand)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultCommand);
        return string.IsNullOrWhiteSpace(explicitExecutable) ? defaultCommand.Trim() : explicitExecutable.Trim();
    }

    /// <summary>Appends <paramref name="flag"/> and <paramref name="value"/> to <paramref name="arguments"/> when <paramref name="value"/> is non-empty.</summary>
    /// <param name="arguments">Destination argument list.</param>
    /// <param name="flag">Option flag such as <c>--model</c>.</param>
    /// <param name="value">Optional flag value.</param>
    public static void AppendOption(List<string> arguments, string flag, string? value)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(flag);

        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        arguments.Add(flag);
        arguments.Add(value.Trim());
    }

    /// <summary>Appends all non-whitespace entries from <paramref name="extraArguments"/> to <paramref name="arguments"/>.</summary>
    /// <param name="arguments">Destination argument list.</param>
    /// <param name="extraArguments">Extra user-supplied CLI flags.</param>
    public static void AppendAll(List<string> arguments, IReadOnlyList<string> extraArguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(extraArguments);

        foreach (var item in extraArguments)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            arguments.Add(item.Trim());
        }
    }

    /// <summary>Builds non-interactive Git and GitHub CLI environment variables.</summary>
    /// <param name="gitHubToken">Optional GitHub bearer token.</param>
    /// <returns>Environment dictionary disabling interactive terminal prompts.</returns>
    public static Dictionary<string, string?> BuildGitEnvironment(string? gitHubToken)
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GH_PROMPT_DISABLED"] = "1", ["GIT_TERMINAL_PROMPT"] = "0" };

        if (!string.IsNullOrWhiteSpace(gitHubToken))
        {
            var token = gitHubToken.Trim();
            env["GH_TOKEN"] = token;
            env["GITHUB_TOKEN"] = token;
        }

        return env;
    }

    /// <summary>Extracts a public <c>https://</c> tunnel endpoint URI from a CLI log line without regular expressions.</summary>
    /// <param name="line">Single log line emitted by a tunnel CLI.</param>
    /// <returns>Parsed public HTTPS URI, or <see langword="null"/> when none is present.</returns>
    public static Uri? TryExtractHttpsUri(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var span = line.AsSpan();
        while (!span.IsEmpty)
        {
            var idx = span.IndexOf(HttpsPrefix, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }

            span = span[idx..];
            var tokenLen = MeasureTokenLength(span);
            var candidate = span[..tokenLen].TrimEnd(TrailingPunctuation);
            if (candidate.Length > HttpsPrefix.Length)
            {
                var text = candidate.ToString();
                if (!IsVendorDocsLink(text)
                    && Uri.TryCreate(text, UriKind.Absolute, out var uri)
                    && uri.Host.Contains('.', StringComparison.Ordinal))
                {
                    return uri;
                }
            }

            span = span[tokenLen..];
        }

        return null;
    }

    /// <summary>Measures contiguous non-whitespace, non-quote characters from the start of <paramref name="span"/>.</summary>
    /// <param name="span">Input character slice.</param>
    /// <returns>Token character count.</returns>
    private static int MeasureTokenLength(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var ch = span[i];
            if (char.IsWhiteSpace(ch) || ch is '"' or '\'' or '<' or '>')
            {
                return i;
            }
        }

        return span.Length;
    }

    /// <summary>Checks whether <paramref name="value"/> specifies a directory component.</summary>
    /// <param name="value">Candidate path.</param>
    /// <returns><see langword="true"/> when rooted or containing separators.</returns>
    private static bool IsPathWithDirectory(string value) =>
        Path.IsPathRooted(value)
        || value.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || value.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Searches <c>PATH</c> entries for <paramref name="fileName"/>.</summary>
    /// <param name="fileName">Executable file name.</param>
    /// <returns>Full path if found; otherwise <see langword="null"/>.</returns>
    private static string? SearchPathVariable(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch (ArgumentException)
            {
                // Ignore invalid PATH segments.
            }
        }

        return null;
    }

    /// <summary>Searches standard user-local and system binary folders on Windows, Linux and macOS.</summary>
    /// <param name="fileName">Executable file name.</param>
    /// <returns>Full path if found; otherwise <see langword="null"/>.</returns>
    private static string? SearchCommonDirectories(string fileName)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        ReadOnlySpan<string> unixDirs =
        [
            Path.Combine(home, ".local", "bin"),
            Path.Combine(home, "bin"),
            "/usr/local/bin",
            "/opt/homebrew/bin",
            "/usr/bin",
        ];

        if (!OperatingSystem.IsWindows())
        {
            foreach (var dir in unixDirs)
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        ReadOnlySpan<string> winDirs =
        [
            Path.Combine(localAppData, "Microsoft", "WinGet", "Links"),
            Path.Combine(programFiles, "cloudflared"),
            Path.Combine(programFiles, "Tailscale"),
        ];

        foreach (var dir in winDirs)
        {
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Excludes vendor help/terms links printed by tunnel CLIs before the live tunnel URL.</summary>
    /// <param name="url">Candidate URL string.</param>
    /// <returns><see langword="true"/> when the URL is documentation rather than a live tunnel.</returns>
    private static bool IsVendorDocsLink(string url) =>
        url.Contains("cloudflare.com/website-terms", StringComparison.OrdinalIgnoreCase)
        || url.Contains("developers.cloudflare.com", StringComparison.OrdinalIgnoreCase)
        || url.Contains("tailscale.com/kb", StringComparison.OrdinalIgnoreCase)
        || url.Contains("learn.microsoft.com", StringComparison.OrdinalIgnoreCase)
        || url.Contains("aka.ms/", StringComparison.OrdinalIgnoreCase)
        || url.Contains("ngrok.com/docs", StringComparison.OrdinalIgnoreCase);
}
