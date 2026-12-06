// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.GitHub;

/// <summary>Tests for <see cref="RepositoryIndex"/> and <see cref="GitHubClientHelpers.ResolveTokenAsync(ReviewerSettings, IProcessRunner, CancellationToken)"/>.</summary>
[DebuggerDisplay("RepositoryIndexTests")]
public sealed class RepositoryIndexTests : IDisposable
{
    /// <summary>Organisation that is allowed.</summary>
    private const string Org = "reactiveui";

    /// <summary>Personal account whose organisation lookup returns 404, so the user endpoint is used.</summary>
    private const string PersonalOwner = "glennawatson";

    /// <summary>More repositories than the index keeps per owner.</summary>
    private const int ManyRepositories = 305;

    /// <summary>Most repositories kept per owner.</summary>
    private const int MaxPerOwner = 300;

    /// <summary>Empty JSON array.</summary>
    private const string EmptyArray = "[]";

    /// <summary>Repository listed twice in the allow list, which must be collected once.</summary>
    private const string ListedRepository = "dotnet/runtime";

    /// <summary>Temporary settings file.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-index-{Guid.NewGuid():N}.json");

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => File.Delete(_settingsPath);

    /// <summary>Verifies a sync collects the signed-in user's allowed repositories, owner repositories with a user fallback, and single listed repositories.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncAsync_CollectsEverySource(CancellationToken cancellationToken)
    {
        var seed = ReviewerSettings.Default with
        {
            GitHubToken = "tok",
            AllowedOwners = [Org, " ", PersonalOwner],
            AllowedRepositories = [ListedRepository, "missing/repo", $"{Org}/repo1", "not-a-slug", ListedRepository],
        };
        using var store = new ReviewerSettingsStore(seed, _settingsPath);
        using var handler = new StubHttpMessageHandler(static request => Respond(request.RequestUri!.AbsolutePath));
        var (api, client) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
        using var ownedClient = client;
        using var index = new RepositoryIndex(api, store, new FakeProcessRunner());

        var repositories = await index.SyncAsync(cancellationToken);

        await Assert.That(index.Current).IsSameReferenceAs(repositories);
        await Assert.That(Names(repositories)).Contains(ListedRepository);
        await Assert.That(Names(repositories)).Contains($"{PersonalOwner}/Tool");
        await Assert.That(Names(repositories)).DoesNotContain("someone/repo1");
        await Assert.That(Names(repositories)).DoesNotContain("missing/repo");
        await Assert.That(CountOwner(repositories, Org)).IsEqualTo(MaxPerOwner);
    }

    /// <summary>Verifies a token without access to the user's repositories falls back to the owner endpoints.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncAsync_UserReposRefused_FallsBackToOwners(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { GitHubToken = "tok", AllowedOwners = [PersonalOwner] }, _settingsPath);
        using var handler = new StubHttpMessageHandler(static request => request.RequestUri!.AbsolutePath == "/user/repos"
            ? (HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}""")
            : Respond(request.RequestUri.AbsolutePath));
        var (api, client) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
        using var ownedClient = client;
        using var index = new RepositoryIndex(api, store, new FakeProcessRunner());

        var repositories = await index.SyncAsync(cancellationToken);

        await Assert.That(Names(repositories)).IsEquivalentTo([$"{PersonalOwner}/Tool"]);
    }

    /// <summary>
    /// Verifies a partial record and a repository of another owner in GitHub's answer are skipped instead of breaking the
    /// sync or being listed. The fuzz tests found the partial record crashed the whole sync.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SyncAsync_PartialOrForeignRecords_AreSkipped(CancellationToken cancellationToken)
    {
        const string Answer = """[{},null,{"owner":{}},{"full_name":"glennawatson/NoName","owner":{"login":"glennawatson"}},{"name":"NoFullName","owner":{"login":"glennawatson"}},{"name":"Tool","full_name":"someone/Tool","owner":{"login":"someone"}},{"name":"Kept","full_name":"glennawatson/Kept","owner":{"login":"glennawatson"}}]""";
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { GitHubToken = "tok", AllowedOwners = [PersonalOwner], AllowedRepositories = ["glennawatson/Gone"] }, _settingsPath);
        using var handler = new StubHttpMessageHandler(static request => request.RequestUri!.AbsolutePath.StartsWith("/repos/", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"name":"Renamed","full_name":"glennawatson/Renamed","owner":{"login":"other"}}""")
            : (HttpStatusCode.OK, Answer));
        var (api, client) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
        using var ownedClient = client;
        using var index = new RepositoryIndex(api, store, new FakeProcessRunner());

        var repositories = await index.SyncAsync(cancellationToken);

        await Assert.That(Names(repositories)).IsEquivalentTo([$"{PersonalOwner}/Kept"]);
    }

    /// <summary>Verifies saving new settings drops repositories that are no longer allowed, and a store change before any sync changes nothing.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SettingsChange_DropsRepositoriesNoLongerAllowed(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { GitHubToken = "tok", AllowedOwners = [Org, PersonalOwner] }, _settingsPath);
        using var handler = new StubHttpMessageHandler(static request => Respond(request.RequestUri!.AbsolutePath));
        var (api, client) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
        using var ownedClient = client;
        using var index = new RepositoryIndex(api, store, new FakeProcessRunner());
        _ = await store.SaveAsync(store.Current, cancellationToken);
        _ = await index.SyncAsync(cancellationToken);
        _ = await store.SaveAsync(store.Current with { AllowedOwners = [PersonalOwner] }, cancellationToken);

        await Assert.That(Names(index.Current)).IsEquivalentTo([$"{PersonalOwner}/Tool"]);
    }

    /// <summary>Verifies open pull requests are listed for an allowed repository and refused for others.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetOpenPullRequestsAsync_AllowedOnly(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { AllowedOwners = [Org] }, _settingsPath);
        using var handler = new StubHttpMessageHandler(static request => Respond(request.RequestUri!.AbsolutePath));
        var (api, client) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult(string.Empty));
        using var ownedClient = client;
        var index = new RepositoryIndex(api, store, new FakeProcessRunner());

        var pulls = await index.GetOpenPullRequestsAsync($" {Org} ", " ReactiveUI ", cancellationToken);

        await Assert.That(pulls.Count).IsEqualTo(1);
        await Assert.That(pulls[0].Head.Sha).IsEqualTo("abc");
        await Assert.That(pulls[0].User.Login).IsEqualTo("dev");
        await Assert.That(async () => await index.GetOpenPullRequestsAsync("dotnet", "runtime", cancellationToken)).Throws<UnauthorizedAccessException>();

        index.Dispose();
        index.Dispose();
        await Assert.That(async () => await index.SyncAsync(cancellationToken)).Throws<ObjectDisposedException>();
    }

    /// <summary>Verifies the token comes from settings, then GH_TOKEN, then GITHUB_TOKEN, then <c>gh auth token</c>, and failures give an empty token.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveTokenAsync_UsesEachSourceInOrder(CancellationToken cancellationToken)
    {
        var withSetting = ReviewerSettings.Default with { GitHubToken = " fromsettings " };
        var none = ReviewerSettings.Default;
        var signedIn = new FakeProcessRunner(static (_, _) => new(0, " fromgh \n", string.Empty), []);
        var signedOut = new FakeProcessRunner(static (_, _) => new(1, string.Empty, "not logged in"), []);
        var notInstalled = new FakeProcessRunner(static (_, _, _) => Task.FromException<ProcessResult>(new InvalidOperationException("no gh")), []);

        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(withSetting, signedIn, static _ => "env", cancellationToken)).IsEqualTo("fromsettings");
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(none, signedIn, static name => name == "GH_TOKEN" ? " fromenv " : null, cancellationToken)).IsEqualTo("fromenv");
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(none, signedIn, static name => name == "GITHUB_TOKEN" ? "fromgithub" : null, cancellationToken)).IsEqualTo("fromgithub");
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(none, signedIn, static _ => " ", cancellationToken)).IsEqualTo("fromgh");
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(none, signedOut, static _ => null, cancellationToken)).IsEmpty();
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(none, notInstalled, static _ => null, cancellationToken)).IsEmpty();
        await Assert.That(await GitHubClientHelpers.ResolveTokenAsync(withSetting, signedIn, cancellationToken)).IsEqualTo("fromsettings");
    }

    /// <summary>Answers a GitHub API request with canned JSON.</summary>
    /// <param name="path">Request path.</param>
    /// <returns>Status and JSON body.</returns>
    private static (HttpStatusCode Status, string Json) Respond(string path) => path switch
    {
        "/user/repos" => (HttpStatusCode.OK, ManyRepos("someone")),
        "/orgs/reactiveui/repos" => (HttpStatusCode.OK, ManyRepos(Org)),
        "/orgs/glennawatson/repos" => (HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
        "/users/glennawatson/repos" => (HttpStatusCode.OK, $"[{Repo(PersonalOwner, "Tool")}]"),
        "/repos/dotnet/runtime" => (HttpStatusCode.OK, Repo("dotnet", "runtime")),
        "/repos/reactiveui/ReactiveUI/pulls" => (HttpStatusCode.OK, """[{"number":7,"title":"Fix","draft":false,"user":{"login":"dev"},"html_url":"https://github.com/reactiveui/ReactiveUI/pull/7","updated_at":"2026-12-01T00:00:00Z","head":{"ref":"fix","sha":"abc"},"base":{"ref":"main","sha":"def"}}]"""),
        _ => (HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
    };

    /// <summary>Builds one repository's JSON.</summary>
    /// <param name="owner">Owner.</param>
    /// <param name="name">Name.</param>
    /// <returns>JSON object.</returns>
    private static string Repo(string owner, string name) =>
        $$"""{"name":"{{name}}","full_name":"{{owner}}/{{name}}","owner":{"login":"{{owner}}"},"private":false}""";

    /// <summary>Builds a page with more repositories than the index keeps per owner.</summary>
    /// <param name="owner">Owner.</param>
    /// <returns>JSON array.</returns>
    private static string ManyRepos(string owner)
    {
        var builder = new StringBuilder("[");
        for (var i = 0; i < ManyRepositories; i++)
        {
            _ = builder.Append(i == 0 ? string.Empty : ",").Append(Repo(owner, $"repo{i}"));
        }

        return builder.Append(']').ToString();
    }

    /// <summary>Gets the full names in <paramref name="repositories"/>.</summary>
    /// <param name="repositories">Repositories.</param>
    /// <returns>Full names.</returns>
    private static List<string> Names(IReadOnlyList<GitHubRepository> repositories)
    {
        var names = new List<string>(repositories.Count);
        foreach (var repository in repositories)
        {
            names.Add(repository.FullName);
        }

        return names;
    }

    /// <summary>Counts the repositories of <paramref name="owner"/>.</summary>
    /// <param name="repositories">Repositories.</param>
    /// <param name="owner">Owner.</param>
    /// <returns>Count.</returns>
    private static int CountOwner(IReadOnlyList<GitHubRepository> repositories, string owner)
    {
        var count = 0;
        foreach (var repository in repositories)
        {
            count += repository.Owner.Login == owner ? 1 : 0;
        }

        return count;
    }
}
