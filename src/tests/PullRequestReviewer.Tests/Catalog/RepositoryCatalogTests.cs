// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Tests.Catalog;

/// <summary>Verifies Refit paged sync, built-in <c>HttpRetryHandler</c> recovery, and <see cref="VirtualClock"/> typeahead streams.</summary>
public sealed class RepositoryCatalogTests
{
    /// <summary>JSON media type header value.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>Maximum retry attempts configured in the retry test.</summary>
    private const int TestMaxRetries = 2;

    /// <summary>Expected indexed repository count across two pages.</summary>
    private const int ExpectedRepoCount = 2;

    /// <summary>Debounce window in milliseconds for virtual clock testing.</summary>
    private const int DebounceMilliseconds = 200;

    /// <summary>Virtual clock advance step in milliseconds.</summary>
    private const int ClockAdvanceMilliseconds = 250;

    /// <summary>Verifies that <see cref="RepositoryCatalog.SyncAsync"/> follows GitHub <c>Link</c> headers and recovers from HTTP 503 via Refit's retry handler.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncAsync_MultiPageLinkHeaderAndTransient503_RecoversAndIndexesAllowedRepos(CancellationToken cancellationToken)
    {
        var attempts = 0;
        using var transport = new StubHttpMessageHandler(req => BuildPagedRepoResponse(req, ref attempts));
        using var retryHandler = ReviewerRefitFactory.CreateGitHubRetryHandler(transport, TestMaxRetries, TimeProvider.System);
        using var httpClient = CreateTestHttpClient(retryHandler);
        var api = ReviewerRefitFactory.CreateGitHubApi(httpClient);
        var policy = new AllowedSourcePolicy(new ReviewerOptions { AllowedOrganisations = ["reactiveui"] });
        using var catalog = new RepositoryCatalog(api, policy);

        var snapshot = await catalog.SyncAsync(hasAuthenticationToken: false, cancellationToken).ConfigureAwait(false);

        await Assert.That(attempts).IsGreaterThanOrEqualTo(TestMaxRetries);
        await Assert.That(snapshot.Repositories.Count).IsEqualTo(ExpectedRepoCount);

        var clock = new VirtualClock();
        using var queries = new Signal<RepositorySearchQuery>();
        var observed = new List<IReadOnlyList<RepositoryEntry>>();
        using var sub = catalog.CreateTypeaheadStream(queries, TimeSpan.FromMilliseconds(DebounceMilliseconds), clock)
            .Subscribe(observed.Add);

        queries.OnNext(new("p"));
        queries.OnNext(new("pr"));
        queries.OnNext(new("prim"));
        clock.AdvanceBy(TimeSpan.FromMilliseconds(ClockAdvanceMilliseconds));

        await Assert.That(observed.Count).IsEqualTo(1);
        await Assert.That(observed[0][0].Name).IsEqualTo("Primitives");
    }

    /// <summary>Creates an in-memory <see cref="HttpClient"/> backed by <paramref name="handler"/>.</summary>
    /// <param name="handler">Inner message handler.</param>
    /// <returns>Configured HTTP client.</returns>
    private static HttpClient CreateTestHttpClient(HttpMessageHandler handler) =>
        new(handler, disposeHandler: false) { BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress };

    /// <summary>Builds simulated HTTP 503 and multi-page <c>Link</c> responses for Refit paging tests.</summary>
    /// <param name="request">Incoming HTTP request.</param>
    /// <param name="attempts">Mutable attempt counter.</param>
    /// <returns>Simulated HTTP response.</returns>
    private static HttpResponseMessage BuildPagedRepoResponse(HttpRequestMessage request, ref int attempts)
    {
        var path = request.RequestUri!.PathAndQuery;
        if (!path.StartsWith("/orgs/reactiveui/repos", StringComparison.Ordinal))
        {
            return new(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, JsonMediaType) };
        }

        attempts++;
        if (attempts == 1)
        {
            var retryResponse = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            _ = retryResponse.Headers.TryAddWithoutValidation("Retry-After", "0");
            return retryResponse;
        }

        if (!path.Contains("page=2", StringComparison.Ordinal))
        {
            const string page1Json =
                """[{"name":"Refit","full_name":"reactiveui/Refit","owner":{"login":"reactiveui"},"default_branch":"main","html_url":"https://github.com/reactiveui/Refit"}]""";
            var page1 = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(page1Json, Encoding.UTF8, JsonMediaType) };
            _ = page1.Headers.TryAddWithoutValidation("Link", "<https://api.github.com/orgs/reactiveui/repos?page=2>; rel=\"next\"");
            return page1;
        }

        const string page2Json =
            """[{"name":"Primitives","full_name":"reactiveui/Primitives","owner":{"login":"reactiveui"},"default_branch":"main","html_url":"https://github.com/reactiveui/Primitives"}]""";
        return new(HttpStatusCode.OK) { Content = new StringContent(page2Json, Encoding.UTF8, JsonMediaType) };
    }

    /// <summary>Minimal delegating stub transport for Refit unit tests.</summary>
    /// <param name="responder">Synchronous request responder.</param>
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
