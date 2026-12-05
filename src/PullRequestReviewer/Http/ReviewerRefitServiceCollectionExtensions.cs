// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using Refit;

namespace PullRequestReviewer.Http;

/// <summary>Registers compile-time generated Refit GitHub clients on <see cref="IServiceCollection"/>.</summary>
public static class ReviewerRefitServiceCollectionExtensions
{
    /// <summary>Extension members registering generated Refit clients on <see cref="IServiceCollection"/>.</summary>
    /// <param name="services">The DI service collection.</param>
    extension(IServiceCollection services)
    {
        /// <summary>Registers <see cref="IGitHubApi"/>, <see cref="IGitHubOAuthApi"/> and <see cref="IGitHubViewerApi"/> with <see cref="HttpRetryHandler"/>.</summary>
        /// <param name="tokenResolver">Resolves the current GitHub token from configuration, environment or <c>gh auth token</c>.</param>
        /// <returns>The <see cref="IHttpClientBuilder"/> for the primary <see cref="IGitHubApi"/> client.</returns>
        public IHttpClientBuilder AddGitHubRefitClients(
            Func<IServiceProvider, HttpRequestMessage, CancellationToken, ValueTask<string>> tokenResolver)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(tokenResolver);

            _ = services
                .AddRefitGeneratedClient<IGitHubOAuthApi>(ReviewerHttpJsonContext.Default)
                .ConfigureHttpClient(static client => client.BaseAddress = ReviewerRefitFactory.GitHubWebBaseAddress)
                .AddHttpMessageHandler(static () => new HttpRetryHandler(ReviewerRefitFactory.CreateGitHubRetryOptions()));

            _ = services
                .AddRefitGeneratedClient<IGitHubViewerApi>(ReviewerHttpJsonContext.Default)
                .ConfigureHttpClient(static client => client.BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress)
                .AddHttpMessageHandler(static () => new HttpRetryHandler(ReviewerRefitFactory.CreateGitHubRetryOptions()));

            return services
                .AddRefitGeneratedClient<IGitHubApi>(
                    ReviewerHttpJsonContext.Default,
                    sp => ReviewerRefitFactory.CreateSettings((req, ct) => tokenResolver(sp, req, ct)))
                .ConfigureHttpClient(static client => client.BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress)
                .AddHttpMessageHandler(static () => new HttpRetryHandler(ReviewerRefitFactory.CreateGitHubRetryOptions()));
        }
    }
}
