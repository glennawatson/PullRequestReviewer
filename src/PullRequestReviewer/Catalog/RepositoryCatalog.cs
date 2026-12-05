// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using Refit;

namespace PullRequestReviewer.Catalog;

/// <summary>Indexes allowed GitHub organisations and personal accounts with <see cref="ReactiveUI.Primitives"/> streams for instant typeahead.</summary>
[DebuggerDisplay("RepositoryCatalog: Count={Current.Repositories.Count}")]
public sealed class RepositoryCatalog : IDisposable
{
    /// <summary>Maximum repositories collected per configured source during synchronization.</summary>
    private const int MaxRepositoriesPerSource = 500;

    /// <summary>GitHub REST page size for paged repository queries.</summary>
    private const int GitHubPageSize = 100;

    /// <summary>GitHub REST page size for open pull request queries.</summary>
    private const int PullRequestPageSize = 50;

    /// <summary>Maximum typeahead limit accepted on reactive queries.</summary>
    private const int MaxTypeaheadLimit = 100;

    /// <summary>Sort parameter passed to GitHub repository endpoints.</summary>
    private const string PushedSort = "pushed";

    /// <summary>Affiliation filter passed when listing authenticated repositories.</summary>
    private const string AuthenticatedAffiliations = "owner,organization_member";

    /// <summary>The Refit GitHub REST client.</summary>
    private readonly IGitHubApi _gitHubApi;

    /// <summary>Clock provider used to stamp synchronization completions.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Replays the latest catalog snapshot to subscribers.</summary>
    private readonly BehaviorSignal<RepositoryCatalogSnapshot> _snapshots = new(RepositoryCatalogSnapshot.Empty);

    /// <summary>Serializes concurrent synchronization calls.</summary>
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    /// <summary>The configured source allow-list policy.</summary>
    private AllowedSourcePolicy _policy;

    /// <summary>Optional active options used to resolve mapped local checkout folders.</summary>
    private ReviewerOptions _options;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="RepositoryCatalog"/> class.</summary>
    /// <param name="gitHubApi">The Refit GitHub REST client.</param>
    /// <param name="policy">The configured source allow-list policy.</param>
    public RepositoryCatalog(IGitHubApi gitHubApi, AllowedSourcePolicy policy)
        : this(gitHubApi, policy, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RepositoryCatalog"/> class.</summary>
    /// <param name="gitHubApi">The Refit GitHub REST client.</param>
    /// <param name="policy">The configured source allow-list policy.</param>
    /// <param name="timeProvider">The clock provider.</param>
    public RepositoryCatalog(IGitHubApi gitHubApi, AllowedSourcePolicy policy, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(gitHubApi);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _gitHubApi = gitHubApi;
        _policy = policy;
        _options = new();
        _timeProvider = timeProvider;
    }

    /// <summary>Gets the live stream of catalog snapshots, replaying the latest snapshot to new subscribers.</summary>
    public IObservable<RepositoryCatalogSnapshot> Snapshots => _snapshots;

    /// <summary>Gets the current catalog snapshot.</summary>
    public RepositoryCatalogSnapshot Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _snapshots.Value;
        }
    }

    /// <summary>Gets the allowed source policy governing this catalog.</summary>
    public AllowedSourcePolicy Policy => Volatile.Read(ref _policy);

    /// <summary>Hot-reloads the allowed source policy and local repository folder mappings.</summary>
    /// <param name="options">The updated reviewer options.</param>
    /// <param name="policy">The updated allow-list policy.</param>
    public void UpdateConfiguration(ReviewerOptions options, AllowedSourcePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(policy);
        Volatile.Write(ref _options, options);
        Volatile.Write(ref _policy, policy);

        var localEntries = DiscoverMappedLocalRepositories(options, policy);
        var merged = new Dictionary<string, RepositoryEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in _snapshots.Value.Repositories)
        {
            if (policy.IsOwnerAllowed(existing.Owner))
            {
                merged[existing.FullName] = existing with
                {
                    LocalCheckoutPath = options.TryResolveLocalRepositoryPath(existing.Owner, existing.Name),
                };
            }
        }

        foreach (var local in localEntries)
        {
            _ = merged.TryAdd(local.FullName, local);
        }

        var list = new List<RepositoryEntry>(merged.Values);
        list.Sort(static (left, right) => string.Compare(left.FullName, right.FullName, StringComparison.OrdinalIgnoreCase));
        _snapshots.OnNext(_snapshots.Value with { Repositories = list });
    }

    /// <summary>Synchronizes repositories for every configured organisation and personal owner using Refit's paged endpoints.</summary>
    /// <param name="hasAuthenticationToken"><see langword="true"/> when an authenticated token is available, enabling private repository discovery.</param>
    /// <param name="cancellationToken">Cancels the GitHub API requests.</param>
    /// <returns>The updated catalog snapshot.</returns>
    public async Task<RepositoryCatalogSnapshot> SyncAsync(bool hasAuthenticationToken, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _syncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _snapshots.OnNext(_snapshots.Value with { IsSyncing = true, LastError = null });

            var byFullName = new Dictionary<string, RepositoryEntry>(StringComparer.OrdinalIgnoreCase);
            var warnings = await FetchAllConfiguredSourcesAsync(hasAuthenticationToken, byFullName, cancellationToken).ConfigureAwait(false);

            var merged = new List<RepositoryEntry>(byFullName.Values);
            merged.Sort(static (left, right) => string.Compare(left.FullName, right.FullName, StringComparison.OrdinalIgnoreCase));

            var errorText = warnings.Count > 0 ? string.Join(" | ", warnings) : null;
            var updated = new RepositoryCatalogSnapshot(merged, false, _timeProvider.GetUtcNow(), errorText);
            _snapshots.OnNext(updated);
            return updated;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _snapshots.OnNext(_snapshots.Value with { IsSyncing = false, LastError = ex.Message });
            throw;
        }
        finally
        {
            _ = _syncGate.Release();
        }
    }

    /// <summary>Searches the currently cached repositories using default filters.</summary>
    /// <param name="query">The user's typeahead query.</param>
    /// <returns>The ranked repository matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IReadOnlyList<RepositoryEntry> Search(string? query) =>
        Search(query, null, RepositoryMatcher.DefaultLimit);

    /// <summary>Searches the currently cached repositories immediately without network round-trips.</summary>
    /// <param name="query">The user's typeahead query.</param>
    /// <param name="ownerFilter">An optional exact owner login filter.</param>
    /// <param name="limit">The maximum number of repositories to return.</param>
    /// <returns>The ranked repository matches.</returns>
    public IReadOnlyList<RepositoryEntry> Search(string? query, string? ownerFilter, int limit)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return RepositoryMatcher.Search(_snapshots.Value.Repositories, query, ownerFilter, limit);
    }

    /// <summary>Builds a debounced <see cref="ReactiveUI.Primitives"/> typeahead pipeline on the default scheduler.</summary>
    /// <param name="queries">The incoming stream of user keystrokes.</param>
    /// <param name="debounce">The quiet window applied to rapid typing.</param>
    /// <returns>An observable sequence of ranked repository lists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IObservable<IReadOnlyList<RepositoryEntry>> CreateTypeaheadStream(
        IObservable<RepositorySearchQuery> queries,
        TimeSpan debounce) =>
        CreateTypeaheadStream(queries, debounce, null);

    /// <summary>Builds a debounced <see cref="ReactiveUI.Primitives"/> typeahead pipeline that coalesces fast keystrokes.</summary>
    /// <param name="queries">The incoming stream of user keystrokes.</param>
    /// <param name="debounce">The quiet window applied to rapid typing.</param>
    /// <param name="scheduler">The optional sequencer (such as a virtual clock in tests).</param>
    /// <returns>An observable sequence of ranked repository lists.</returns>
    public IObservable<IReadOnlyList<RepositoryEntry>> CreateTypeaheadStream(
        IObservable<RepositorySearchQuery> queries,
        TimeSpan debounce,
        ISequencer? scheduler)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentOutOfRangeException.ThrowIfLessThan(debounce, TimeSpan.Zero);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var calmQueries = debounce == TimeSpan.Zero
            ? queries.DistinctUntilChanged()
            : queries.Throttle(debounce, scheduler).DistinctUntilChanged();

        return calmQueries.CombineLatest(
            _snapshots,
            static (query, snapshot) => RepositoryMatcher.Search(
                snapshot.Repositories,
                query.Text,
                query.OwnerFilter,
                Math.Clamp(query.Limit, 1, MaxTypeaheadLimit)));
    }

    /// <summary>Lists open pull requests for an allowed repository, optionally filtered by quick-search text.</summary>
    /// <param name="owner">The allowed repository owner.</param>
    /// <param name="repository">The repository name.</param>
    /// <param name="filter">Optional number or title substring filter.</param>
    /// <param name="cancellationToken">Cancels the GitHub API call.</param>
    /// <returns>The matching open pull requests.</returns>
    public async Task<IReadOnlyList<GitHubPullRequestSummary>> ListOpenPullRequestsAsync(
        string owner,
        string repository,
        string? filter,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        Volatile.Read(ref _policy).EnsureRepositoryAllowed(owner, repository);

        var open = await _gitHubApi
            .ListPullRequestsAsync(owner, repository, "open", PullRequestPageSize, cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(filter) ? open : FilterPullRequests(open, filter);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _snapshots.Dispose();
        _syncGate.Dispose();
    }

    /// <summary>Discovers local Git checkouts mapped under <see cref="ReviewerOptions.LocalRepositoryLocations"/>.</summary>
    /// <param name="options">Input options value.</param>
    /// <param name="policy">Input policy value.</param>
    /// <returns>Computed result value.</returns>
    private static List<RepositoryEntry> DiscoverMappedLocalRepositories(ReviewerOptions options, AllowedSourcePolicy policy)
    {
        var discovered = new List<RepositoryEntry>();
        foreach (var mapping in options.LocalRepositoryLocations)
        {
            if (string.IsNullOrWhiteSpace(mapping.Target) || string.IsNullOrWhiteSpace(mapping.LocalPath))
            {
                continue;
            }

            var target = mapping.Target.Trim();
            var slash = target.IndexOf('/');
            if (slash > 0 && slash < target.Length - 1)
            {
                AddDirectLocalMapping(discovered, policy, target[..slash], target[(slash + 1)..], mapping.LocalPath);
            }
            else
            {
                AddOwnerRootSubfolders(discovered, policy, target, mapping.LocalPath);
            }
        }

        return discovered;
    }

    /// <summary>Adds an explicit <c>owner/repo</c> local checkout mapping when allowed and present on disk.</summary>
    /// <param name="discovered">Destination list.</param>
    /// <param name="policy">Allow-list policy.</param>
    /// <param name="owner">Owner login.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="localPath">Mapped local directory.</param>
    private static void AddDirectLocalMapping(
        List<RepositoryEntry> discovered,
        AllowedSourcePolicy policy,
        string owner,
        string repo,
        string localPath)
    {
        if (!policy.TryGetSourceKind(owner, out var kind) || !Directory.Exists(localPath))
        {
            return;
        }

        discovered.Add(new(
            owner,
            repo,
            $"{owner}/{repo}",
            kind,
            "Mapped local repository checkout",
            "main",
            IsPrivate: false,
            $"https://github.com/{owner}/{repo}",
            PushedAt: null,
            Path.GetFullPath(localPath)));
    }

    /// <summary>Scans a mapped owner root directory for child Git repositories.</summary>
    /// <param name="discovered">Destination list.</param>
    /// <param name="policy">Allow-list policy.</param>
    /// <param name="owner">Owner login.</param>
    /// <param name="rootPath">Owner root directory.</param>
    private static void AddOwnerRootSubfolders(
        List<RepositoryEntry> discovered,
        AllowedSourcePolicy policy,
        string owner,
        string rootPath)
    {
        if (!policy.TryGetSourceKind(owner, out var ownerKind) || !Directory.Exists(rootPath))
        {
            return;
        }

        foreach (var subDir in Directory.GetDirectories(rootPath))
        {
            var repoName = Path.GetFileName(subDir);
            if (!AllowedSourcePolicy.IsValidGitHubSlug(repoName) || !Directory.Exists(Path.Combine(subDir, ".git")))
            {
                continue;
            }

            discovered.Add(new(
                owner,
                repoName,
                $"{owner}/{repoName}",
                ownerKind,
                "Discovered local git checkout",
                "main",
                IsPrivate: false,
                $"https://github.com/{owner}/{repoName}",
                PushedAt: null,
                Path.GetFullPath(subDir)));
        }
    }

    /// <summary>Filters open pull requests against a user needle matching number, title, author or branch.</summary>
    /// <param name="items">Input items value.</param>
    /// <param name="filter">Input filter value.</param>
    /// <returns>Computed result value.</returns>
    private static List<GitHubPullRequestSummary> FilterPullRequests(
        IReadOnlyList<GitHubPullRequestSummary> items,
        string filter)
    {
        var needle = filter.AsSpan().Trim().TrimStart('#');
        var matches = new List<GitHubPullRequestSummary>();
        foreach (var item in items)
        {
            var numberText = item.Number.ToString(CultureInfo.InvariantCulture);
            if (numberText.AsSpan().StartsWith(needle, StringComparison.OrdinalIgnoreCase)
                || item.Title.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase)
                || item.User.Login.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase)
                || item.Head.Ref.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(item);
            }
        }

        return matches;
    }

    /// <summary>Fetches repositories from authenticated and public GitHub endpoints, recording non-fatal source warnings.</summary>
    /// <param name="hasAuthenticationToken"><see langword="true"/> to enable has authentication token; otherwise, <see langword="false"/>.</param>
    /// <param name="destination">Input destination value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<List<string>> FetchAllConfiguredSourcesAsync(
        bool hasAuthenticationToken,
        Dictionary<string, RepositoryEntry> destination,
        CancellationToken cancellationToken)
    {
        List<string> warnings = [];

        if (hasAuthenticationToken)
        {
            try
            {
                var authPages = _gitHubApi.ListAuthenticatedRepositories(AuthenticatedAffiliations, GitHubPageSize, PushedSort);
                await CollectPagedAsync(authPages, destination, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or ApiException)
            {
                warnings.Add($"Authenticated listing warning: {ex.Message}");
            }
        }

        var activeOptions = Volatile.Read(ref _options);
        var activePolicy = Volatile.Read(ref _policy);
        foreach (var local in DiscoverMappedLocalRepositories(activeOptions, activePolicy))
        {
            _ = destination.TryAdd(local.FullName, local);
        }

        foreach (var (login, kind) in activePolicy.ConfiguredSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var sequence = kind == RepositorySourceKind.Organisation
                    ? _gitHubApi.ListOrganisationRepositories(login, GitHubPageSize, PushedSort)
                    : _gitHubApi.ListUserRepositories(login, GitHubPageSize, PushedSort);
                await CollectPagedAsync(sequence, destination, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or ApiException)
            {
                warnings.Add($"{login}: {ex.Message}");
            }
        }

        return warnings;
    }

    /// <summary>Enumerates up to <see cref="MaxRepositoriesPerSource"/> items from a Refit paged sequence.</summary>
    /// <param name="sequence">Input sequence value.</param>
    /// <param name="destination">Input destination value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task CollectPagedAsync(
        PagedEnumerable<ApiResponse<List<GitHubRepository>>, GitHubRepository> sequence,
        Dictionary<string, RepositoryEntry> destination,
        CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var repo in sequence.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            AddIfAllowed(repo, destination);
            count++;
            if (count >= MaxRepositoriesPerSource)
            {
                break;
            }
        }
    }

    /// <summary>Adds <paramref name="repo"/> into <paramref name="destination"/> if non-archived and in the allow-list.</summary>
    /// <param name="repo">Input repo value.</param>
    /// <param name="destination">Input destination value.</param>
    private void AddIfAllowed(GitHubRepository repo, Dictionary<string, RepositoryEntry> destination)
    {
        var activePolicy = Volatile.Read(ref _policy);
        if (repo.IsArchived
            || !AllowedSourcePolicy.IsValidGitHubSlug(repo.Owner.Login)
            || !AllowedSourcePolicy.IsValidGitHubSlug(repo.Name)
            || !activePolicy.TryGetSourceKind(repo.Owner.Login, out var sourceKind))
        {
            return;
        }

        var localPath = Volatile.Read(ref _options).TryResolveLocalRepositoryPath(repo.Owner.Login, repo.Name);
        var fullName = string.IsNullOrWhiteSpace(repo.FullName) ? $"{repo.Owner.Login}/{repo.Name}" : repo.FullName;
        destination[fullName] = new(
            repo.Owner.Login,
            repo.Name,
            fullName,
            sourceKind,
            repo.Description,
            string.IsNullOrWhiteSpace(repo.DefaultBranch) ? "main" : repo.DefaultBranch,
            repo.IsPrivate,
            repo.HtmlUrl,
            repo.PushedAt,
            localPath);
    }
}
