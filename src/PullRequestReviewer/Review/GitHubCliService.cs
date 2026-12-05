// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Review;

/// <summary>Wraps host <c>gh</c> CLI credential resolution, GitHub user lookup, review publishing and post-publish verification.</summary>
[DebuggerDisplay("GitHubCliService: Executable={_options.GitHubCliExecutable}")]
public sealed class GitHubCliService : IDisposable
{
    /// <summary>Minutes to cache a successfully resolved <c>gh</c> token and user identity.</summary>
    private const int TokenCacheMinutes = 5;

    /// <summary>Environment variable carrying a GitHub CLI bearer token.</summary>
    private const string GhTokenEnvVar = "GH_TOKEN";

    /// <summary>Environment variable disabling interactive GitHub CLI prompts.</summary>
    private const string GhPromptDisabledEnvVar = "GH_PROMPT_DISABLED";

    /// <summary>Reviewer configuration.</summary>
    private readonly ReviewerOptions _options;

    /// <summary>Process command runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Serializes host credential resolution.</summary>
    private readonly SemaphoreSlim _credentialGate = new(1, 1);

    /// <summary>Cached host credentials and user identity.</summary>
    private GitHubSandboxCredentials? _cachedCredentials;

    /// <summary>Expiration timestamp for <see cref="_cachedCredentials"/>.</summary>
    private DateTimeOffset _cacheExpiry = DateTimeOffset.MinValue;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="GitHubCliService"/> class.</summary>
    /// <param name="options">The reviewer configuration.</param>
    /// <param name="commandRunner">The process command runner.</param>
    public GitHubCliService(ReviewerOptions options, ICommandRunner commandRunner)
        : this(options, commandRunner, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitHubCliService"/> class.</summary>
    /// <param name="options">The reviewer configuration.</param>
    /// <param name="commandRunner">The process command runner.</param>
    /// <param name="timeProvider">The clock provider.</param>
    public GitHubCliService(ReviewerOptions options, ICommandRunner commandRunner, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options;
        _commandRunner = commandRunner;
        _timeProvider = timeProvider;
    }

    /// <summary>Resolves the default cross-platform <c>gh</c> configuration folder when it exists on disk.</summary>
    /// <param name="explicitOverride">Optional configured override directory.</param>
    /// <returns>The existing full directory path, or <see langword="null"/>.</returns>
    public static string? ResolveGitHubConfigDirectory(string? explicitOverride)
    {
        if (!string.IsNullOrWhiteSpace(explicitOverride))
        {
            return Directory.Exists(explicitOverride) ? Path.GetFullPath(explicitOverride) : null;
        }

        var envConfig = Environment.GetEnvironmentVariable("GH_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(envConfig) && Directory.Exists(envConfig))
        {
            return Path.GetFullPath(envConfig);
        }

        var candidate = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitHub CLI")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "gh");

        return Directory.Exists(candidate) ? candidate : null;
    }

    /// <summary>Resolves a GitHub bearer token from options, environment variables or <c>gh auth token</c>.</summary>
    /// <param name="cancellationToken">Cancels the CLI lookup.</param>
    /// <returns>The resolved token, or an empty string when unauthenticated.</returns>
    public async ValueTask<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        var credentials = await ResolveSandboxCredentialsAsync(cancellationToken).ConfigureAwait(false);
        return credentials.GitHubToken;
    }

    /// <summary>Resolves the host's <c>gh</c> token, config folder and Git/GitHub user identity for sandbox passthrough.</summary>
    /// <param name="cancellationToken">Cancels CLI queries.</param>
    /// <returns>The resolved <see cref="GitHubSandboxCredentials"/>.</returns>
    public async ValueTask<GitHubSandboxCredentials> ResolveSandboxCredentialsAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var now = _timeProvider.GetUtcNow();
        if (_cachedCredentials is not null && now < _cacheExpiry)
        {
            return _cachedCredentials;
        }

        await _credentialGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _timeProvider.GetUtcNow();
            if (_cachedCredentials is not null && now < _cacheExpiry)
            {
                return _cachedCredentials;
            }

            var resolved = await QueryHostCredentialsAsync(cancellationToken).ConfigureAwait(false);
            _cachedCredentials = resolved;
            _cacheExpiry = now.AddMinutes(string.IsNullOrEmpty(resolved.GitHubToken) ? 1 : TokenCacheMinutes);
            return resolved;
        }
        finally
        {
            _ = _credentialGate.Release();
        }
    }

    /// <summary>Posts a verified review to GitHub via <c>gh pr review</c> using the user's credentials and confirms delivery.</summary>
    /// <param name="parameters">The pull request and verified review payload.</param>
    /// <param name="onLog">Optional callback receiving CLI output lines.</param>
    /// <param name="cancellationToken">Cancels the <c>gh</c> commands.</param>
    /// <returns>The confirmed pull request or review URL reported by <c>gh</c>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>gh pr review</c> or <c>gh pr view</c> fails.</exception>
    public async Task<string> PublishAndConfirmReviewAsync(
        PublishReviewParameters parameters,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parameters.PullNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameters.VerifiedMarkdown);

        var credentials = await ResolveSandboxCredentialsAsync(cancellationToken).ConfigureAwait(false);
        var envOverrides = BuildHostCredentialEnvironment(credentials);

        var effectiveVerdict = parameters.Verdict == ReviewVerdict.Approve && !_options.AllowApproveVerdict
            ? ReviewVerdict.Comment
            : parameters.Verdict;

        var bodyFilePath = Path.Combine(parameters.WorkspacePath, "published-review.md");
        await File.WriteAllTextAsync(bodyFilePath, parameters.VerifiedMarkdown, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        var verdictFlag = SelectVerdictFlag(effectiveVerdict);
        var repoSlug = $"{parameters.Owner}/{parameters.Repository}";
        var numberText = parameters.PullNumber.ToString(CultureInfo.InvariantCulture);

        var publishResult = await _commandRunner.RunAsync(
            new(
                _options.GitHubCliExecutable,
                ["pr", "review", numberText, "--repo", repoSlug, verdictFlag, "--body-file", bodyFilePath],
                parameters.WorkspacePath,
                EnvironmentOverrides: envOverrides),
            onLog,
            cancellationToken).ConfigureAwait(false);

        if (!publishResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"gh pr review failed with exit code {publishResult.ExitCode}: {publishResult.StandardError.Trim()}");
        }

        var verifyResult = await _commandRunner.RunAsync(
            new(
                _options.GitHubCliExecutable,
                ["pr", "view", numberText, "--repo", repoSlug, "--json", "url,reviews,comments"],
                parameters.WorkspacePath,
                EnvironmentOverrides: envOverrides),
            onLog,
            cancellationToken).ConfigureAwait(false);

        if (!verifyResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"gh pr view confirmation failed with exit code {verifyResult.ExitCode}: {verifyResult.StandardError.Trim()}");
        }

        return ExtractConfirmedUrl(verifyResult.StandardOutput, parameters.Owner, parameters.Repository, parameters.PullNumber);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _credentialGate.Dispose();
    }

    /// <summary>Builds non-interactive environment overrides carrying resolved <c>gh</c> credentials.</summary>
    /// <param name="credentials">Input credentials value.</param>
    /// <returns>Computed result value.</returns>
    internal static Dictionary<string, string?> BuildHostCredentialEnvironment(GitHubSandboxCredentials credentials)
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        env[GhPromptDisabledEnvVar] = "1";
        env["GIT_TERMINAL_PROMPT"] = "0";

        if (!string.IsNullOrWhiteSpace(credentials.GitHubToken))
        {
            env[GhTokenEnvVar] = credentials.GitHubToken;
            env["GITHUB_TOKEN"] = credentials.GitHubToken;
        }

        if (!string.IsNullOrWhiteSpace(credentials.GitHubConfigDirectory))
        {
            env["GH_CONFIG_DIR"] = credentials.GitHubConfigDirectory;
        }

        if (!string.IsNullOrWhiteSpace(credentials.AuthorName))
        {
            env["GIT_AUTHOR_NAME"] = credentials.AuthorName;
            env["GIT_COMMITTER_NAME"] = credentials.AuthorName;
        }

        if (!string.IsNullOrWhiteSpace(credentials.AuthorEmail))
        {
            env["GIT_AUTHOR_EMAIL"] = credentials.AuthorEmail;
            env["GIT_COMMITTER_EMAIL"] = credentials.AuthorEmail;
        }

        return env;
    }

    /// <summary>Maps <see cref="ReviewVerdict"/> to the corresponding <c>gh pr review</c> CLI flag.</summary>
    /// <param name="verdict">Input verdict value.</param>
    /// <returns>Computed result value.</returns>
    private static string SelectVerdictFlag(ReviewVerdict verdict) =>
        verdict switch
        {
            ReviewVerdict.RequestChanges => "--request-changes",
            ReviewVerdict.Approve => "--approve",
            ReviewVerdict.Comment => "--comment",
            _ => "--comment",
        };

    /// <summary>Extracts the pull request URL from <c>gh pr view --json</c> output.</summary>
    /// <param name="jsonOutput">Input json output value.</param>
    /// <param name="owner">Input owner value.</param>
    /// <param name="repository">Input repository value.</param>
    /// <param name="pullNumber">Input pull number value.</param>
    /// <returns>Computed result value.</returns>
    private static string ExtractConfirmedUrl(string jsonOutput, string owner, string repository, int pullNumber)
    {
        var fallback = string.Create(CultureInfo.InvariantCulture, $"https://github.com/{owner}/{repository}/pull/{pullNumber}");
        if (string.IsNullOrWhiteSpace(jsonOutput))
        {
            return fallback;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonOutput);
            if (doc.RootElement.TryGetProperty("url", out var urlElement)
                && urlElement.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(urlElement.GetString()))
            {
                return urlElement.GetString()!;
            }
        }
        catch (JsonException)
        {
            // Fall back to canonical PR URL when gh output is non-JSON text.
        }

        return fallback;
    }

    /// <summary>Parses <c>login</c>, <c>name</c> and <c>email</c> from <c>gh api user</c> JSON output.</summary>
    /// <param name="json">Input json value.</param>
    /// <returns>Computed result value.</returns>
    private static (string? Login, string? Name, string? Email) ParseGitHubUserJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var login = root.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
            var displayName = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var email = root.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return (login, displayName, email);
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    /// <summary>Queries the host environment, <c>gh</c> CLI and <c>git config</c> for credentials and identity.</summary>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<GitHubSandboxCredentials> QueryHostCredentialsAsync(CancellationToken cancellationToken)
    {
        var configDir = ResolveGitHubConfigDirectory(_options.Agent.Sandbox.GitHubConfigDirectory);
        var token = await ResolveRawTokenAsync(cancellationToken).ConfigureAwait(false);

        string? login = null;
        string? authorName = null;
        string? authorEmail = null;

        if (_options.Agent.Sandbox.PassthroughGitUserIdentity)
        {
            if (!string.IsNullOrEmpty(token))
            {
                (login, authorName, authorEmail) = await TryQueryGhUserAsync(token, cancellationToken).ConfigureAwait(false);
            }

            authorName ??= await TryReadGitConfigValueAsync("user.name", cancellationToken).ConfigureAwait(false) ?? login;
            authorEmail ??= await TryReadGitConfigValueAsync("user.email", cancellationToken).ConfigureAwait(false);
        }

        return new(
            _options.Agent.Sandbox.PassthroughGitHubCredentials ? token : string.Empty,
            _options.Agent.Sandbox.PassthroughGitHubCredentials ? configDir : null,
            login,
            authorName,
            authorEmail);
    }

    /// <summary>Resolves the raw GitHub token from configuration, environment or <c>gh auth token</c>.</summary>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<string> ResolveRawTokenAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_options.GitHubToken))
        {
            return _options.GitHubToken.Trim();
        }

        var envToken = Environment.GetEnvironmentVariable(GhTokenEnvVar) ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(envToken))
        {
            return envToken.Trim();
        }

        try
        {
            var result = await _commandRunner
                .RunAsync(new(_options.GitHubCliExecutable, ["auth", "token"]), null, cancellationToken)
                .ConfigureAwait(false);
            return result.IsSuccess ? result.StandardOutput.Trim() : string.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return string.Empty;
        }
    }

    /// <summary>Queries <c>gh api user</c> for the authenticated GitHub login, display name and email.</summary>
    /// <param name="token">Input token value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<(string? Login, string? Name, string? Email)> TryQueryGhUserAsync(
        string token,
        CancellationToken cancellationToken)
    {
        try
        {
            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            env[GhTokenEnvVar] = token;
            env[GhPromptDisabledEnvVar] = "1";
            var result = await _commandRunner
                .RunAsync(new(_options.GitHubCliExecutable, ["api", "user"], EnvironmentOverrides: env), null, cancellationToken)
                .ConfigureAwait(false);
            return result.IsSuccess ? ParseGitHubUserJson(result.StandardOutput) : (null, null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, null, null);
        }
    }

    /// <summary>Reads a single <c>git config --global</c> setting best-effort.</summary>
    /// <param name="key">Input key value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<string?> TryReadGitConfigValueAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _commandRunner
                .RunAsync(new(_options.GitExecutable, ["config", "--get", key]), null, cancellationToken)
                .ConfigureAwait(false);
            var trimmed = result.StandardOutput.Trim();
            return result.IsSuccess && trimmed.Length > 0 ? trimmed : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
