// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using Refit;

namespace PullRequestReviewer.GitHub;

/// <summary>Reactive repository catalog backed by <see cref="IGitHubApi"/> and <see cref="ReactiveUI.Primitives"/> signals.</summary>
[DebuggerDisplay("RepositoryIndex: Count={Current.Count}")]
public sealed class RepositoryIndex : IDisposable
{
    /// <summary>GitHub REST page size.</summary>
    private const int PageSize = 100;

    /// <summary>Maximum repositories indexed per configured owner.</summary>
    private const int MaxPerOwner = 300;

    /// <summary>Sort order passed to GitHub repository endpoints.</summary>
    private const string PushedSort = "pushed";

    /// <summary>Refit GitHub client.</summary>
    private readonly IGitHubApi _api;

    /// <summary>Settings store supplying allowed owners and local paths.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Process runner used to detect <c>gh</c> authentication.</summary>
    private readonly IProcessRunner _processRunner;

    /// <summary>Subscription re-resolving local checkout paths whenever settings change.</summary>
    private readonly IDisposable _settingsSubscription;

    /// <summary>Serializes concurrent catalog sync operations.</summary>
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    /// <summary>Replays the latest indexed repository list to subscribers.</summary>
    private readonly BehaviorSignal<IReadOnlyList<GitHubRepository>> _repositories = new([]);

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="RepositoryIndex"/> class.</summary>
    /// <param name="api">Refit GitHub REST client.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    public RepositoryIndex(
        IGitHubApi api,
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(processRunner);

        _api = api;
        _settingsStore = settingsStore;
        _processRunner = processRunner;

        _settingsSubscription = settingsStore.Changed.Subscribe(RefreshLocalPaths);
    }

    /// <summary>Gets the latest snapshot of indexed repositories.</summary>
    public IReadOnlyList<GitHubRepository> Current => _repositories.Value;

    /// <summary>Builds a debounced reactive typeahead stream combining <paramref name="queries"/> with the indexed repositories, updating after every sync.</summary>
    /// <param name="queries">Observable stream of user search text and optional owner filter.</param>
    /// <param name="quietWindow">Quiet period before evaluating a new search term.</param>
    /// <returns>Observable stream of ranked repository matches.</returns>
    public IObservable<IReadOnlyList<GitHubRepository>> CreateTypeaheadStream(
        IObservable<(string Query, string? Owner)> queries,
        TimeSpan quietWindow)
    {
        ArgumentNullException.ThrowIfNull(queries);
        return queries
            .EmitIfQuiet(quietWindow)
            .DistinctUntilChanged()
            .CombineLatest(
                _repositories,
                static (q, repos) => RepositoryMatcher.Search(repos, q.Query, q.Owner));
    }

    /// <summary>Synchronizes repositories for all configured <see cref="ReviewerSettings.AllowedOwners"/>.</summary>
    /// <param name="cancellationToken">Cancels the HTTP requests.</param>
    /// <returns>Updated list of indexed repositories.</returns>
    public async Task<IReadOnlyList<GitHubRepository>> SyncAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _syncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = _settingsStore.Current;
            var byFullName = new Dictionary<string, GitHubRepository>(StringComparer.OrdinalIgnoreCase);

            var token = await GitHubClientHelpers.ResolveTokenAsync(settings, _processRunner, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                await CollectAuthenticatedAsync(settings, byFullName, cancellationToken).ConfigureAwait(false);
            }

            foreach (var owner in settings.AllowedOwners)
            {
                if (!string.IsNullOrWhiteSpace(owner))
                {
                    await CollectOwnerRepositoriesAsync(owner.Trim(), settings, byFullName, cancellationToken).ConfigureAwait(false);
                }
            }

            await CollectListedRepositoriesAsync(settings, byFullName, cancellationToken).ConfigureAwait(false);

            var list = new List<GitHubRepository>(byFullName.Values);
            list.Sort(static (a, b) => string.Compare(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase));
            _repositories.OnNext(list);
            return list;
        }
        finally
        {
            _ = _syncGate.Release();
        }
    }

    /// <summary>Lists open pull requests for an allowed repository.</summary>
    /// <param name="owner">Allowed repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>Open pull requests.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when <paramref name="owner"/> is not in <see cref="ReviewerSettings.AllowedOwners"/>.</exception>
    public async Task<IReadOnlyList<GitHubPullRequest>> GetOpenPullRequestsAsync(
        string owner,
        string repo,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repo);

        if (!_settingsStore.Current.IsRepositoryAllowed(owner, repo))
        {
            throw new UnauthorizedAccessException($"{owner}/{repo} is not in the allowed organisations or repositories.");
        }

        return await _api
            .ListPullRequestsAsync(owner.Trim(), repo.Trim(), "open", PageSize, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _settingsSubscription.Dispose();
        _repositories.Dispose();
        _syncGate.Dispose();
    }

    /// <summary>Parses a listed <c>owner/repo</c> slug that has not been collected yet.</summary>
    /// <param name="slug">Listed repository.</param>
    /// <param name="sink">Repositories collected so far.</param>
    /// <returns>The owner and repository, or <see langword="null"/> when the slug is invalid or already collected.</returns>
    private static (string Owner, string Repo)? ParseNewSlug(string slug, Dictionary<string, GitHubRepository> sink) =>
        RepositoryMatcher.TryParseRepositorySlug(slug, out var owner, out var repo) && !sink.ContainsKey($"{owner}/{repo}")
            ? (owner, repo)
            : null;

    /// <summary>Enumerates a paged Refit repository stream, returning <see langword="false"/> on 404 so personal accounts fall back cleanly.</summary>
    /// <param name="stream">Paged repository sequence.</param>
    /// <param name="settings">Active settings.</param>
    /// <param name="sink">Destination dictionary.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when enumeration succeeded; <see langword="false"/> when not found.</returns>
    private static async Task<bool> TryCollectStreamAsync(
        PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> stream,
        ReviewerSettings settings,
        Dictionary<string, GitHubRepository> sink,
        CancellationToken cancellationToken)
    {
        // An explicit enumerator avoids the unreachable null check the compiler adds to await foreach.
        var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        try
        {
            for (var count = 0; count < MaxPerOwner && await enumerator.MoveNextAsync().ConfigureAwait(false); count++)
            {
                AddIfAllowed(enumerator.Current, settings, sink);
            }

            return true;
        }
        catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Adds a repository GitHub returned when it is complete and the settings allow it.</summary>
    /// <param name="repo">Repository from GitHub.</param>
    /// <param name="settings">Active settings.</param>
    /// <param name="sink">Deduplicating repository dictionary.</param>
    private static void AddIfAllowed(GitHubRepository? repo, ReviewerSettings settings, Dictionary<string, GitHubRepository> sink)
    {
        // GitHub can answer with a partial record, or with a repository that was renamed or moved to another owner,
        // so only complete records the settings allow are listed.
        if (repo?.Owner?.Login is not { } login || repo.Name is null || repo.FullName is null || !settings.IsRepositoryAllowed(login, repo.Name))
        {
            return;
        }

        sink[repo.FullName] = AttachLocalPath(repo, settings);
    }

    /// <summary>Attaches a resolved <see cref="GitHubRepository.LocalPath"/> when mapped in <paramref name="settings"/>.</summary>
    /// <param name="repo">Source repository.</param>
    /// <param name="settings">Active settings.</param>
    /// <returns>Repository with populated <see cref="GitHubRepository.LocalPath"/>.</returns>
    private static GitHubRepository AttachLocalPath(GitHubRepository repo, ReviewerSettings settings) =>
        repo with { LocalPath = settings.TryResolveLocalCheckout(repo.Owner.Login, repo.Name) };

    /// <summary>Collects private and public repositories visible to the authenticated token when their owner is allowed.</summary>
    /// <param name="settings">Active settings.</param>
    /// <param name="sink">Deduplicating repository dictionary.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous enumeration.</returns>
    private async Task CollectAuthenticatedAsync(
        ReviewerSettings settings,
        Dictionary<string, GitHubRepository> sink,
        CancellationToken cancellationToken)
    {
        var enumerator = _api.ListAuthenticatedRepositories("owner,organization_member", PageSize, PushedSort).GetAsyncEnumerator(cancellationToken);
        try
        {
            for (var count = 0; count < MaxPerOwner && await enumerator.MoveNextAsync().ConfigureAwait(false); count++)
            {
                AddIfAllowed(enumerator.Current, settings, sink);
            }
        }
        catch (ApiException)
        {
            // Fall back to per-owner public/org endpoints if /user/repos is restricted by token scope.
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Adds each repository listed on its own in <see cref="ReviewerSettings.AllowedRepositories"/>.</summary>
    /// <param name="settings">Active settings.</param>
    /// <param name="sink">Deduplicating repository dictionary.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the lookups.</returns>
    private async Task CollectListedRepositoriesAsync(
        ReviewerSettings settings,
        Dictionary<string, GitHubRepository> sink,
        CancellationToken cancellationToken)
    {
        foreach (var slug in settings.RepositoryAllowList)
        {
            if (ParseNewSlug(slug, sink) is not var (owner, repo))
            {
                continue;
            }

            try
            {
                AddIfAllowed(await _api.GetRepositoryAsync(owner, repo, cancellationToken).ConfigureAwait(false), settings, sink);
            }
            catch (ApiException)
            {
                // A listed repository that no longer exists or is not visible to the token is skipped.
            }
        }
    }

    /// <summary>Collects repositories for a single allowed organisation or personal owner.</summary>
    /// <param name="owner">Owner login.</param>
    /// <param name="settings">Active settings.</param>
    /// <param name="sink">Deduplicating repository dictionary.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous enumeration.</returns>
    private async Task CollectOwnerRepositoriesAsync(
        string owner,
        ReviewerSettings settings,
        Dictionary<string, GitHubRepository> sink,
        CancellationToken cancellationToken)
    {
        if (await TryCollectStreamAsync(_api.ListOrgRepositories(owner, PageSize, PushedSort), settings, sink, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        _ = await TryCollectStreamAsync(_api.ListUserRepositories(owner, PageSize, PushedSort), settings, sink, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates local paths and filters cached repositories when settings are saved.</summary>
    /// <param name="settings">Updated settings.</param>
    private void RefreshLocalPaths(ReviewerSettings settings)
    {
        var current = _repositories.Value;
        if (current.Count == 0)
        {
            return;
        }

        var updated = new List<GitHubRepository>(current.Count);
        foreach (var repo in current)
        {
            if (!settings.IsRepositoryAllowed(repo.Owner.Login, repo.Name))
            {
                continue;
            }

            updated.Add(AttachLocalPath(repo, settings));
        }

        _repositories.OnNext(updated);
    }
}
