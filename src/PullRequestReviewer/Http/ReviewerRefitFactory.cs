// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using Refit;

namespace PullRequestReviewer.Http;

/// <summary>Creates compile-time generated Refit clients with Refit's built-in <see cref="HttpRetryHandler"/> and source-generated JSON.</summary>
public static class ReviewerRefitFactory
{
    /// <summary>Default retry count for transient HTTP and rate-limit failures.</summary>
    private const int DefaultMaxRetriesValue = 3;

    /// <summary>Gets the default retry count for transient HTTP and rate-limit failures.</summary>
    public static int DefaultMaxRetries => DefaultMaxRetriesValue;

    /// <summary>Gets the default GitHub REST API base address.</summary>
    public static Uri GitHubApiBaseAddress { get; } = new("https://api.github.com");

    /// <summary>Gets the default GitHub web OAuth base address.</summary>
    public static Uri GitHubWebBaseAddress { get; } = new("https://github.com");

    /// <summary>Builds Refit's GitHub-aware <see cref="HttpRetryOptions"/> honouring <c>Retry-After</c> and <c>x-ratelimit-reset</c>.</summary>
    /// <returns>The configured retry options.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static HttpRetryOptions CreateGitHubRetryOptions() =>
        CreateGitHubRetryOptions(DefaultMaxRetriesValue, TimeProvider.System);

    /// <summary>Builds Refit's GitHub-aware <see cref="HttpRetryOptions"/> with explicit retry count and clock.</summary>
    /// <param name="maxRetries">The maximum retry attempts after the initial send.</param>
    /// <param name="timeProvider">Clock and timer provider.</param>
    /// <returns>The configured retry options.</returns>
    public static HttpRetryOptions CreateGitHubRetryOptions(int maxRetries, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return new() { MaxRetries = maxRetries, DelayProvider = RetryDelayProviders.GitHub, TimeProvider = timeProvider };
    }

    /// <summary>Creates a Refit <see cref="HttpRetryHandler"/> configured for GitHub rate-limit and transient recovery.</summary>
    /// <param name="innerHandler">The inner transport handler.</param>
    /// <param name="maxRetries">The maximum retry attempts.</param>
    /// <param name="timeProvider">Clock and timer provider.</param>
    /// <returns>The configured <see cref="HttpRetryHandler"/>.</returns>
    public static HttpRetryHandler CreateGitHubRetryHandler(
        HttpMessageHandler innerHandler,
        int maxRetries,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(innerHandler);
        return new(CreateGitHubRetryOptions(maxRetries, timeProvider)) { InnerHandler = innerHandler };
    }

    /// <summary>Creates <see cref="RefitSettings"/> wired to <see cref="ReviewerHttpJsonContext"/> with no bearer header.</summary>
    /// <returns>The configured <see cref="RefitSettings"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RefitSettings CreateSettings() =>
        CreateSettings(static (_, _) => ValueTask.FromResult(string.Empty));

    /// <summary>Creates <see cref="RefitSettings"/> wired to <see cref="ReviewerHttpJsonContext"/> and Refit's built-in token getter.</summary>
    /// <param name="tokenGetter">Asynchronous bearer token provider; returning an empty string omits the header.</param>
    /// <returns>The configured <see cref="RefitSettings"/>.</returns>
    public static RefitSettings CreateSettings(Func<HttpRequestMessage, CancellationToken, ValueTask<string>> tokenGetter)
    {
        ArgumentNullException.ThrowIfNull(tokenGetter);
        return new(SystemTextJsonContentSerializer.ForContext(ReviewerHttpJsonContext.Default)) { AuthorizationHeaderValueGetter = tokenGetter };
    }

    /// <summary>Creates a standalone generated <see cref="IGitHubApi"/> client without authentication.</summary>
    /// <param name="httpClient">The HTTP client; its base address defaults to <see cref="GitHubApiBaseAddress"/>.</param>
    /// <returns>The generated <see cref="IGitHubApi"/> client.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IGitHubApi CreateGitHubApi(HttpClient httpClient) =>
        CreateGitHubApi(httpClient, static (_, _) => ValueTask.FromResult(string.Empty));

    /// <summary>Creates a standalone generated <see cref="IGitHubApi"/> client with an asynchronous token provider.</summary>
    /// <param name="httpClient">The HTTP client; its base address defaults to <see cref="GitHubApiBaseAddress"/>.</param>
    /// <param name="tokenGetter">Asynchronous GitHub token provider.</param>
    /// <returns>The generated <see cref="IGitHubApi"/> client.</returns>
    public static IGitHubApi CreateGitHubApi(
        HttpClient httpClient,
        Func<HttpRequestMessage, CancellationToken, ValueTask<string>> tokenGetter)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(tokenGetter);
        httpClient.BaseAddress ??= GitHubApiBaseAddress;
        return RestService.ForGenerated<IGitHubApi>(httpClient, ReviewerHttpJsonContext.Default, CreateSettings(tokenGetter));
    }

    /// <summary>Creates a standalone generated <see cref="IGitHubOAuthApi"/> client.</summary>
    /// <param name="httpClient">The HTTP client; its base address defaults to <see cref="GitHubWebBaseAddress"/>.</param>
    /// <returns>The generated <see cref="IGitHubOAuthApi"/> client.</returns>
    public static IGitHubOAuthApi CreateGitHubOAuthApi(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        httpClient.BaseAddress ??= GitHubWebBaseAddress;
        return RestService.ForGenerated<IGitHubOAuthApi>(httpClient, ReviewerHttpJsonContext.Default);
    }

    /// <summary>Creates a standalone generated <see cref="IGitHubViewerApi"/> client.</summary>
    /// <param name="httpClient">The HTTP client; its base address defaults to <see cref="GitHubApiBaseAddress"/>.</param>
    /// <returns>The generated <see cref="IGitHubViewerApi"/> client.</returns>
    public static IGitHubViewerApi CreateGitHubViewerApi(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        httpClient.BaseAddress ??= GitHubApiBaseAddress;
        return RestService.ForGenerated<IGitHubViewerApi>(httpClient, ReviewerHttpJsonContext.Default);
    }

    /// <summary>Creates a standalone generated <see cref="IPullRequestReviewerApi"/> client for agentic or CLI callers.</summary>
    /// <param name="httpClient">The HTTP client pointing at the local or tunneled PullRequestReviewer host.</param>
    /// <param name="bearerToken">Invite, session or owner bearer token.</param>
    /// <returns>The generated <see cref="IPullRequestReviewerApi"/> client.</returns>
    public static IPullRequestReviewerApi CreateReviewerApi(HttpClient httpClient, string bearerToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(bearerToken);
        var trimmed = bearerToken.Trim();
        return RestService.ForGenerated<IPullRequestReviewerApi>(
            httpClient,
            ReviewerHttpJsonContext.Default,
            CreateSettings((_, _) => ValueTask.FromResult(trimmed)));
    }

    /// <summary>Creates a standalone generated <see cref="IReviewerUiApi"/> client for Blazor WebAssembly and UI hosts.</summary>
    /// <param name="httpClient">The HTTP client pointing at the local or tunneled PullRequestReviewer host.</param>
    /// <returns>The generated <see cref="IReviewerUiApi"/> client.</returns>
    public static IReviewerUiApi CreateUiApi(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        return RestService.ForGenerated<IReviewerUiApi>(httpClient, ReviewerHttpJsonContext.Default);
    }
}
