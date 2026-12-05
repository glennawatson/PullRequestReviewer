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
public sealed partial class RepositoryMatcherTests
{
    /// <summary>Quiet window in milliseconds used for the typeahead test.</summary>
    private const int QuietWindowMilliseconds = 5;

    /// <summary>Sample repository list shared as immutable test data.</summary>
    private static readonly IReadOnlyList<GitHubRepository> SampleRepos =
    [
        new("HyperPDFLibrary", "glennawatson/HyperPDFLibrary", new("glennawatson"), null, false, null, null, "/local/hpl"),
        new("ReactiveUI", "reactiveui/ReactiveUI", new("reactiveui"), "MVVM framework", false, null, null, null),
        new("Primitives", "reactiveui/Primitives", new("reactiveui"), null, false, null, null, null),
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

    /// <summary>Verifies a pull request URL or shorthand whose owner or repository is not a valid name is refused.</summary>
    /// <param name="input">Pull request reference.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("https://github.com/%20/ReactiveUI/pull/7")]
    [Arguments("https://github.com/reactiveui/..git/pull/7")]
    [Arguments("https://github.com/-reactiveui/ReactiveUI/pull/7")]
    [Arguments("react ui/ReactiveUI#7")]
    [Arguments("reactiveui/Reactive$UI#7")]
    [Arguments("reactiveui/ReactiveUI/extra#7")]
    [Arguments("\\\\‮\\\\~")]
    [Arguments("ftp://github.com/reactiveui/ReactiveUI/pull/7")]
    public async Task TryParsePullRequest_InvalidName_IsRefused(string input)
    {
        var parsed = RepositoryMatcher.TryParsePullRequest(input, out var target);

        await Assert.That(parsed).IsFalse();
        await Assert.That(target).IsNull();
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
            var seed = ReviewerSettings.Default with { AllowedOwners = ["reactiveui"], GitHubToken = "tok" };
            using var store = new ReviewerSettingsStore(seed, tempConfig);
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
