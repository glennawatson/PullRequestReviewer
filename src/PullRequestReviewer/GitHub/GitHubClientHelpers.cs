// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using Refit;

namespace PullRequestReviewer.GitHub;

/// <summary>Static helpers for creating compile-time generated <see cref="IGitHubApi"/> Refit clients and resolving <c>gh</c> tokens.</summary>
public static class GitHubClientHelpers
{
    /// <summary>Default maximum retries for GitHub transient and rate-limit responses.</summary>
    private const int DefaultMaxRetries = 3;

    /// <summary>Gets the GitHub REST API v3 base URI.</summary>
    public static Uri ApiBaseUri { get; } = new("https://api.github.com");

    /// <summary>Creates a compile-time generated <see cref="IGitHubApi"/> backed by <see cref="HttpRetryHandler"/> and source-generated JSON.</summary>
    /// <param name="innerHandler">Underlying HTTP transport handler.</param>
    /// <param name="tokenGetter">Async callback resolving a GitHub bearer token.</param>
    /// <returns>Configured <see cref="IGitHubApi"/> client and owned <see cref="HttpClient"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (IGitHubApi Api, HttpClient HttpClient) CreateClient(
        HttpMessageHandler innerHandler,
        Func<CancellationToken, ValueTask<string>> tokenGetter) =>
        CreateClient(innerHandler, tokenGetter, TimeProvider.System);

    /// <summary>Creates a compile-time generated <see cref="IGitHubApi"/> backed by <see cref="HttpRetryHandler"/> and source-generated JSON.</summary>
    /// <param name="innerHandler">Underlying HTTP transport handler.</param>
    /// <param name="tokenGetter">Async callback resolving a GitHub bearer token.</param>
    /// <param name="timeProvider">Clock provider for retry backoff.</param>
    /// <returns>Configured <see cref="IGitHubApi"/> client and owned <see cref="HttpClient"/>.</returns>
    public static (IGitHubApi Api, HttpClient HttpClient) CreateClient(
        HttpMessageHandler innerHandler,
        Func<CancellationToken, ValueTask<string>> tokenGetter,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(innerHandler);
        ArgumentNullException.ThrowIfNull(tokenGetter);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var retryOptions = new HttpRetryOptions { MaxRetries = DefaultMaxRetries, DelayProvider = RetryDelayProviders.GitHub, TimeProvider = timeProvider };
        var retryHandler = new HttpRetryHandler(retryOptions) { InnerHandler = innerHandler };
        var httpClient = new HttpClient(retryHandler, disposeHandler: true) { BaseAddress = ApiBaseUri };
        var refitSettings = RefitSettings.ForJsonContext(GitHubJsonContext.Default, allowReflectionFallback: false);
        refitSettings.AuthorizationHeaderValueGetter = (_, ct) => tokenGetter(ct);

        var api = RestService.ForGenerated<IGitHubApi>(httpClient, refitSettings);
        return (api, httpClient);
    }

    /// <summary>Resolves a GitHub token from <see cref="ReviewerSettings.GitHubToken"/>, environment variables or <c>gh auth token</c>.</summary>
    /// <param name="settings">Current reviewer settings.</param>
    /// <param name="processRunner">Process runner used to query <c>gh auth token</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resolved GitHub token, or an empty string when unavailable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<string> ResolveTokenAsync(
        ReviewerSettings settings,
        IProcessRunner processRunner,
        CancellationToken cancellationToken) =>
        ResolveTokenAsync(settings, processRunner, Environment.GetEnvironmentVariable, cancellationToken);

    /// <summary>Resolves a GitHub token from <see cref="ReviewerSettings.GitHubToken"/>, <c>GH_TOKEN</c>, <c>GITHUB_TOKEN</c> or <c>gh auth token</c>.</summary>
    /// <param name="settings">Current reviewer settings.</param>
    /// <param name="processRunner">Process runner used to query <c>gh auth token</c>.</param>
    /// <param name="readVariable">Reads an environment variable.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resolved GitHub token, or an empty string when unavailable.</returns>
    internal static async ValueTask<string> ResolveTokenAsync(
        ReviewerSettings settings,
        IProcessRunner processRunner,
        Func<string, string?> readVariable,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(processRunner);

        if (!string.IsNullOrWhiteSpace(settings.GitHubToken))
        {
            return settings.GitHubToken.Trim();
        }

        var envToken = readVariable("GH_TOKEN") ?? readVariable("GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(envToken))
        {
            return envToken.Trim();
        }

        try
        {
            var result = await processRunner
                .RunAsync(new("gh", ["auth", "token"]), outputObserver: null, cancellationToken)
                .ConfigureAwait(false);
            return result.Succeeded ? result.StandardOutput.Trim() : string.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return string.Empty;
        }
    }
}
