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

    /// <summary>Operating system, locale and proxy variables a coding CLI needs to start and reach its model service.</summary>
    private static readonly HashSet<string> AgentVariableNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "PATH", "HOME", "USER", "LOGNAME", "LANG", "LANGUAGE", "TERM", "TZ", "TMPDIR", "TEMP", "TMP",
        "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "XDG_STATE_HOME", "XDG_RUNTIME_DIR",
        "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "ALL_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
        "SystemRoot", "SystemDrive", "windir", "USERPROFILE", "USERNAME", "APPDATA", "LOCALAPPDATA", "ProgramData",
        "ProgramFiles", "ProgramFiles(x86)", "CommonProgramFiles", "ComSpec", "PATHEXT", "HOMEDRIVE", "HOMEPATH",
        "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS",
        "CODEX_HOME", "CLAUDE_CONFIG_DIR", "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY", "OPENAI_BASE_URL", "GEMINI_API_KEY",
    ];

    /// <summary>Prefixes of locale and coding CLI sign-in variables passed to the agent.</summary>
    private static readonly string[] AgentVariablePrefixes = ["LC_", "ANTHROPIC_"];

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
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> starts with <c>-</c>, which the CLI would read as another option.</exception>
    public static void AppendOption(List<string> arguments, string flag, string? value)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(flag);

        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        arguments.Add(flag);
        arguments.Add(RequireOptionValue(value, flag));
    }

    /// <summary>Trims <paramref name="value"/> and refuses one that a CLI would parse as an option instead of a value.</summary>
    /// <param name="value">Option value.</param>
    /// <param name="flag">Option the value belongs to, for the error message.</param>
    /// <returns>The trimmed value.</returns>
    /// <exception cref="ArgumentException">Thrown when the value starts with <c>-</c> or contains a line break.</exception>
    public static string RequireOptionValue(string value, string flag)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim();
        if (trimmed.StartsWith('-') || trimmed.Contains('\n', StringComparison.Ordinal) || trimmed.Contains('\r', StringComparison.Ordinal))
        {
            throw new ArgumentException($"The value for {flag} cannot start with '-' or contain a line break.", nameof(value));
        }

        return trimmed;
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
    /// <returns>Environment dictionary disabling interactive terminal prompts and Git LFS downloads.</returns>
    public static Dictionary<string, string?> BuildGitEnvironment(string? gitHubToken)
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GH_PROMPT_DISABLED"] = "1", ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_LFS_SKIP_SMUDGE"] = "1" };

        if (!string.IsNullOrWhiteSpace(gitHubToken))
        {
            var token = gitHubToken.Trim();
            env["GH_TOKEN"] = token;
            env["GITHUB_TOKEN"] = token;
        }

        return env;
    }

    /// <summary>Copies only the variables a coding CLI needs to run and sign in from <paramref name="source"/>.</summary>
    /// <param name="source">Variables to filter, normally this process's environment.</param>
    /// <returns>Environment for a child started with <see cref="ProcessSpec.InheritEnvironment"/> set to <see langword="false"/>; GitHub tokens and other secrets are never copied.</returns>
    public static Dictionary<string, string?> BuildAgentEnvironment(IReadOnlyDictionary<string, string?> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var pair in source)
        {
            if (IsAllowedAgentVariable(pair.Key))
            {
                env[pair.Key] = pair.Value;
            }
        }

        env["GH_PROMPT_DISABLED"] = "1";
        env["GIT_TERMINAL_PROMPT"] = "0";
        env["GIT_LFS_SKIP_SMUDGE"] = "1";
        return env;
    }

    /// <summary>Reads this process's environment into a dictionary.</summary>
    /// <returns>Current environment variables.</returns>
    public static Dictionary<string, string?> ReadCurrentEnvironment()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                env[key] = entry.Value as string;
            }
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

    /// <summary>Checks whether <paramref name="name"/> is an operating system, locale, proxy or coding CLI sign-in variable.</summary>
    /// <param name="name">Environment variable name.</param>
    /// <returns><see langword="true"/> when the agent may receive it.</returns>
    private static bool IsAllowedAgentVariable(string name) =>
        AgentVariableNames.Contains(name) || StartsWithAny(name, AgentVariablePrefixes);

    /// <summary>Checks whether <paramref name="name"/> starts with any of <paramref name="prefixes"/>, ignoring case.</summary>
    /// <param name="name">Variable name.</param>
    /// <param name="prefixes">Allowed prefixes.</param>
    /// <returns><see langword="true"/> on a match.</returns>
    private static bool StartsWithAny(string name, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
