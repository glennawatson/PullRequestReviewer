// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.GitHub;

/// <summary>Tests for <see cref="RepositoryMatcher"/> and <see cref="RepositoryIndex"/> reactive streams.</summary>
[DebuggerDisplay("RepositoryMatcherTests")]
public sealed class RepositoryMatcherTests
{
    /// <summary>Quiet window in milliseconds used for the typeahead test.</summary>
    private const int QuietWindowMilliseconds = 5;

    /// <summary>Sample repository list shared as immutable test data.</summary>
    private static readonly IReadOnlyList<GitHubRepository> SampleRepos =
    [
        new() { Name = "HyperPDFLibrary", FullName = "glennawatson/HyperPDFLibrary", Owner = new() { Login = "glennawatson" }, LocalPath = "/local/hpl" },
        new() { Name = "ReactiveUI", FullName = "reactiveui/ReactiveUI", Owner = new() { Login = "reactiveui" }, Description = "MVVM framework" },
        new() { Name = "Primitives", FullName = "reactiveui/Primitives", Owner = new() { Login = "reactiveui" } },
    ];

    /// <summary>Verifies camelCase initials rank <c>HyperPDFLibrary</c> first when typing <c>hpl</c>.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Search_CamelCaseInitials_MatchesExpectedRepository(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = RepositoryMatcher.Search(SampleRepos, "hpl");

        await Assert.That(results.Count).IsEqualTo(1);
        await Assert.That(results[0].FullName).IsEqualTo("glennawatson/HyperPDFLibrary");
    }

    /// <summary>Verifies <see cref="RepositoryMatcher.TryParsePullRequest"/> parses both shorthand and GitHub pull URLs.</summary>
    /// <param name="input">Raw pull request reference.</param>
    /// <param name="expectedOwner">Expected owner.</param>
    /// <param name="expectedRepo">Expected repository.</param>
    /// <param name="expectedNumber">Expected PR number.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("reactiveui/ReactiveUI#412", "reactiveui", "ReactiveUI", 412)]
    [Arguments("https://github.com/glennawatson/HyperPDFLibrary/pull/88/files", "glennawatson", "HyperPDFLibrary", 88)]
    public async Task TryParsePullRequest_ValidInputs_ExtractsTarget(
        string input,
        string expectedOwner,
        string expectedRepo,
        int expectedNumber,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parsed = RepositoryMatcher.TryParsePullRequest(input, out var target);
        PullRequestTarget expected = new(expectedOwner, expectedRepo, expectedNumber);

        await Assert.That(parsed).IsTrue();
        await Assert.That(target).IsEqualTo(expected);
    }

    /// <summary>Verifies <see cref="RepositoryIndex.CreateTypeaheadStream"/> emits filtered repositories as queries arrive.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateTypeaheadStream_QueryPushed_EmitsMatchingRepositories(CancellationToken cancellationToken)
    {
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-idx-{Guid.NewGuid():N}.json");
        try
        {
            using var store = new ReviewerSettingsStore(new() { AllowedOwners = ["reactiveui"], GitHubToken = "tok" }, tempConfig);
            using var handler = new StubHttpMessageHandler(static req =>
            {
                var path = req.RequestUri?.AbsolutePath ?? string.Empty;
                return path.Contains("/user/repos", StringComparison.Ordinal)
                    ? (HttpStatusCode.OK, """[{"name":"ReactiveUI","full_name":"reactiveui/ReactiveUI","owner":{"login":"reactiveui"}},{"name":"Primitives","full_name":"reactiveui/Primitives","owner":{"login":"reactiveui"}}]""")
                    : (HttpStatusCode.OK, "[]");
            });

            var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
            using var ownedClient = httpClient;
            using var index = new RepositoryIndex(api, store, new FakeProcessRunner());

            _ = await index.SyncAsync(cancellationToken);

            using var queries = new BehaviorSignal<(string Query, string? Owner)>(("prim", null));
            var matchesTcs = new TaskCompletionSource<IReadOnlyList<GitHubRepository>>(TaskCreationOptions.RunContinuationsAsynchronously);

            using var sub = index
                .CreateTypeaheadStream(queries, TimeSpan.FromMilliseconds(QuietWindowMilliseconds))
                .Subscribe(list =>
                {
                    if (list.Count == 1 && list[0].Name == "Primitives")
                    {
                        _ = matchesTcs.TrySetResult(list);
                    }
                });

            var emitted = await matchesTcs.Task.WaitAsync(cancellationToken);
            await Assert.That(emitted[0].FullName).IsEqualTo("reactiveui/Primitives");
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }
}
