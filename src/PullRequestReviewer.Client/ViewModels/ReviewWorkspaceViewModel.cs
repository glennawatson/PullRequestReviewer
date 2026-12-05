// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Client.Models;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using Refit;

namespace PullRequestReviewer.Client.ViewModels;

/// <summary>Drives fast repository typeahead, open pull request browsing and live review progress inspection.</summary>
[DebuggerDisplay("ReviewWorkspaceViewModel: Query={SearchQuery}, Selected={SelectedRepository?.FullName}")]
public sealed class ReviewWorkspaceViewModel : ReactiveObject, IDisposable
{
    /// <summary>Maximum repositories requested per typeahead query.</summary>
    private const int SearchResultLimit = 25;

    /// <summary>Maximum minutes an active feed polling loop stays open.</summary>
    private const int MaxFeedWatchMinutes = 20;

    /// <summary>Debounce window applied to repository typeahead keystrokes.</summary>
    private static readonly TimeSpan TypeaheadDebounce = TimeSpan.FromMilliseconds(120);

    /// <summary>Interval between incremental feed polls while a review job is active.</summary>
    private static readonly TimeSpan FeedPollInterval = TimeSpan.FromMilliseconds(850);

    /// <summary>Generated Refit UI API client.</summary>
    private readonly IReviewerUiApi _api;

    /// <summary>Callback reporting status or error banners to the studio shell.</summary>
    private readonly Action<string, bool> _notifyBanner;

    /// <summary>Reactive signal carrying raw repository search text.</summary>
    private readonly BehaviorSignal<string> _querySignal = new(string.Empty);

    /// <summary>Subscription for debounced typeahead queries.</summary>
    private readonly IDisposable _typeaheadSubscription;

    /// <summary>Current repository search input.</summary>
    private string _searchQuery = string.Empty;

    /// <summary>Pull request filter text within the selected repository.</summary>
    private string _pullRequestFilter = string.Empty;

    /// <summary>Whether scratch dependency inspection should be forced even without manifest diff matches.</summary>
    private bool _forceDependencyCheck;

    /// <summary>Cancellation source governing active job feed polling.</summary>
    private CancellationTokenSource? _feedWatchCts;

    /// <summary>Atomic disposal latch.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewWorkspaceViewModel"/> class.</summary>
    /// <param name="api">Typed Refit UI API client.</param>
    /// <param name="notifyBanner">Status banner callback.</param>
    public ReviewWorkspaceViewModel(IReviewerUiApi api, Action<string, bool> notifyBanner)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(notifyBanner);

        _api = api;
        _notifyBanner = notifyBanner;

        _typeaheadSubscription = _querySignal
            .Throttle(TypeaheadDebounce)
            .DistinctUntilChanged()
            .Subscribe(query => _ = SearchRepositoriesSafeAsync(query));
    }

    /// <summary>Gets or sets the repository or PR URL search query.</summary>
    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            var previous = _searchQuery;
            _ = this.RaiseAndSetIfChanged(ref _searchQuery, value);
            if (!string.Equals(previous, value, StringComparison.Ordinal))
            {
                OnSearchQueryChanged(value);
            }
        }
    }

    /// <summary>Gets or sets the active GitHub owner filter pill.</summary>
    public string? SelectedOwnerFilter
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets or sets the open pull request filter string.</summary>
    public string PullRequestFilter
    {
        get => _pullRequestFilter;
        set => _ = this.RaiseAndSetIfChanged(ref _pullRequestFilter, value);
    }

    /// <summary>Gets or sets a value indicating whether scratch dependency verification is forced for the next review.</summary>
    public bool ForceDependencyCheck
    {
        get => _forceDependencyCheck;
        set => _ = this.RaiseAndSetIfChanged(ref _forceDependencyCheck, value);
    }

    /// <summary>Gets or sets a manual pull request number to trigger directly.</summary>
    public int? ManualPullRequestNumber
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets or sets the keyboard-highlighted repository row index.</summary>
    public int HighlightedIndex
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the parsed <c>owner/repo#PR</c> input when <see cref="SearchQuery"/> directly identifies a pull request.</summary>
    public ParsedPullRequestInput? DirectPullRequestMatch
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the ranked repository search matches.</summary>
    public IReadOnlyList<RepositoryEntry> MatchingRepositories
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = [];

    /// <summary>Gets the currently selected repository.</summary>
    public RepositoryEntry? SelectedRepository
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the open pull requests for <see cref="SelectedRepository"/>.</summary>
    public IReadOnlyList<GitHubPullRequestSummary> OpenPullRequests
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = [];

    /// <summary>Gets recent review jobs visible to the signed-in caller.</summary>
    public IReadOnlyList<ReviewJobSummary> RecentJobs
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = [];

    /// <summary>Gets the currently inspected review job.</summary>
    public ReviewJobSummary? SelectedJob
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the live progress events collected for <see cref="SelectedJob"/>.</summary>
    public IReadOnlyList<ReviewJobEvent> SelectedJobEvents
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = [];

    /// <summary>Gets or sets the active detail tab inside the review inspector.</summary>
    public ReviewOutputTab ActiveOutputTab
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets a value indicating whether a network load operation is running.</summary>
    public bool IsBusy
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Determines whether <paramref name="stage"/> represents a completed terminal state.</summary>
    /// <param name="stage">The review pipeline stage.</param>
    /// <returns><see langword="true"/> if terminal; otherwise, <see langword="false"/>.</returns>
    public static bool IsTerminalStage(ReviewStage stage) =>
        stage is ReviewStage.Completed or ReviewStage.Failed or ReviewStage.Canceled or ReviewStage.AwaitingApproval;

    /// <summary>Loads initial repository search results and recent review jobs.</summary>
    /// <param name="cancellationToken">Cancels the HTTP requests.</param>
    /// <returns>A task representing the asynchronous load.</returns>
    public async Task RefreshWorkspaceAsync(CancellationToken cancellationToken)
    {
        await SearchRepositoriesNowAsync(_searchQuery, cancellationToken).ConfigureAwait(false);
        var jobs = await _api.ListReviewsAsync(cancellationToken).ConfigureAwait(false);
        RecentJobs = jobs;

        if (SelectedJob is null && jobs.Count > 0)
        {
            await InspectJobAsync(jobs[0].JobId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Executes an immediate repository typeahead search without waiting for debounce.</summary>
    /// <param name="query">Search text.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous search.</returns>
    public async Task SearchRepositoriesNowAsync(string? query, CancellationToken cancellationToken)
    {
        var results = await _api
            .SearchRepositoriesAsync(query, SelectedOwnerFilter, SearchResultLimit, cancellationToken)
            .ConfigureAwait(false);
        MatchingRepositories = results;
        HighlightedIndex = 0;

        if (SelectedRepository is null && results.Count == 1)
        {
            await SelectRepositoryAsync(results[0], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Applies an owner filter pill and refreshes matching repositories.</summary>
    /// <param name="owner">Owner login, or <see langword="null"/> to show all allowed owners.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous refresh.</returns>
    public async Task SetOwnerFilterAsync(string? owner, CancellationToken cancellationToken)
    {
        SelectedOwnerFilter = owner;
        await SearchRepositoriesNowAsync(_searchQuery, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Synchronizes the host's GitHub repository catalog on demand.</summary>
    /// <param name="cancellationToken">Cancels the synchronization.</param>
    /// <returns>A task representing the asynchronous sync.</returns>
    public async Task SyncCatalogAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var snapshot = await _api.SyncRepositoriesAsync(cancellationToken).ConfigureAwait(false);
            await SearchRepositoriesNowAsync(_searchQuery, cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Indexed {snapshot.Repositories.Count} allowed repositories.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Catalog sync failed: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Moves the keyboard highlight cursor up or down within <see cref="MatchingRepositories"/>.</summary>
    /// <param name="delta">Signed step offset.</param>
    public void MoveHighlight(int delta)
    {
        if (MatchingRepositories.Count == 0)
        {
            HighlightedIndex = 0;
            return;
        }

        HighlightedIndex = Math.Clamp(HighlightedIndex + delta, 0, MatchingRepositories.Count - 1);
    }

    /// <summary>Confirms the highlighted repository or triggers a direct PR URL match on Enter.</summary>
    /// <param name="cancellationToken">Cancels the resulting request.</param>
    /// <returns>A task representing the asynchronous action.</returns>
    public async Task ConfirmHighlightedAsync(CancellationToken cancellationToken)
    {
        if (DirectPullRequestMatch is { PullNumber: { } prNum } direct)
        {
            await TriggerReviewAsync(direct.Owner, direct.Repository, prNum, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (HighlightedIndex >= 0 && HighlightedIndex < MatchingRepositories.Count)
        {
            await SelectRepositoryAsync(MatchingRepositories[HighlightedIndex], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Selects <paramref name="repository"/> and loads its open pull requests.</summary>
    /// <param name="repository">The chosen repository.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous load.</returns>
    public async Task SelectRepositoryAsync(RepositoryEntry repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        SelectedRepository = repository;
        await LoadOpenPullRequestsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reloads open pull requests for <see cref="SelectedRepository"/> using <see cref="PullRequestFilter"/>.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous load.</returns>
    public async Task LoadOpenPullRequestsAsync(CancellationToken cancellationToken)
    {
        if (SelectedRepository is not { } repo)
        {
            OpenPullRequests = [];
            return;
        }

        IsBusy = true;
        try
        {
            var pulls = await _api
                .ListOpenPullRequestsAsync(repo.Owner, repo.Name, _pullRequestFilter, cancellationToken)
                .ConfigureAwait(false);
            OpenPullRequests = pulls;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Could not load open pull requests for {repo.FullName}: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Enqueues a verified AI review job and starts watching its progress feed.</summary>
    /// <param name="owner">Repository owner login.</param>
    /// <param name="repository">Repository name.</param>
    /// <param name="pullNumber">Pull request number.</param>
    /// <param name="cancellationToken">Cancels the enqueue request.</param>
    /// <returns>A task representing the asynchronous enqueue.</returns>
    public async Task TriggerReviewAsync(
        string owner,
        string repository,
        int pullNumber,
        CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var request = new TriggerReviewRequest(owner, repository, pullNumber, _forceDependencyCheck);
            var created = await _api.EnqueueReviewAsync(request, cancellationToken).ConfigureAwait(false);

            SelectedJob = created;
            SelectedJobEvents = [];
            ActiveOutputTab = ReviewOutputTab.LiveEvents;

            RecentJobs = await _api.ListReviewsAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Queued verified review for {owner}/{repository}#{pullNumber}.", false);
            StartWatchingJobFeed(created.JobId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Failed to start review: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Loads a job's latest summary and event slice, continuing live polling if still running.</summary>
    /// <param name="jobId">Review job identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous load.</returns>
    public async Task InspectJobAsync(string jobId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        StopWatchingJobFeed();

        var slice = await _api.GetReviewFeedAsync(jobId, afterIndex: 0, cancellationToken).ConfigureAwait(false);
        SelectedJob = slice.Summary;
        SelectedJobEvents = slice.Events;

        if (!IsTerminalStage(slice.Summary.Stage))
        {
            StartWatchingJobFeed(jobId, slice.NextIndex);
        }
    }

    /// <summary>Approves and publishes a review job waiting in <see cref="ReviewStage.AwaitingApproval"/>.</summary>
    /// <param name="cancellationToken">Cancels the approval call.</param>
    /// <returns>A task representing the asynchronous publish.</returns>
    public async Task ApproveSelectedJobAsync(CancellationToken cancellationToken)
    {
        if (SelectedJob is not { } current)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var published = await _api.ApproveReviewAsync(current.JobId, cancellationToken).ConfigureAwait(false);
            SelectedJob = published;
            var slice = await _api.GetReviewFeedAsync(current.JobId, afterIndex: 0, cancellationToken).ConfigureAwait(false);
            SelectedJobEvents = slice.Events;
            RecentJobs = await _api.ListReviewsAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Published verified review to GitHub for {published.Owner}/{published.Repository}#{published.PullNumber}.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Failed to publish approved review: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Cancels the currently selected review job.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task representing the asynchronous cancellation.</returns>
    public async Task CancelSelectedJobAsync(CancellationToken cancellationToken)
    {
        if (SelectedJob is not { } current)
        {
            return;
        }

        try
        {
            StopWatchingJobFeed();
            await _api.CancelReviewAsync(current.JobId, cancellationToken).ConfigureAwait(false);
            await InspectJobAsync(current.JobId, cancellationToken).ConfigureAwait(false);
            RecentJobs = await _api.ListReviewsAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Cancelled review job {current.JobId}.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Could not cancel job: {ex.Message}", true);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _typeaheadSubscription.Dispose();
        _querySignal.Dispose();
        _feedWatchCts?.Cancel();
        _feedWatchCts?.Dispose();
        _feedWatchCts = null;
    }

    /// <summary>Updates <see cref="DirectPullRequestMatch"/> and pushes <paramref name="query"/> into the debounced signal.</summary>
    /// <param name="query">Updated search text.</param>
    private void OnSearchQueryChanged(string query)
    {
        var hasDirectPr = AllowedSourcePolicy.TryParseInput(query, out var parsed) && parsed.PullNumber.HasValue;
        DirectPullRequestMatch = hasDirectPr ? parsed : null;
        _querySignal.OnNext(query);
    }

    /// <summary>Executes a background debounced repository query while ignoring transient HTTP errors.</summary>
    /// <param name="query">Search text.</param>
    /// <returns>A task representing the asynchronous lookup.</returns>
    private async Task SearchRepositoriesSafeAsync(string query)
    {
        try
        {
            await SearchRepositoriesNowAsync(query, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Transient search errors should not fault the debounced subscription.
        }
        catch (ApiException)
        {
            // Ignore unauthenticated or transient status codes during rapid typing.
        }
    }

    /// <summary>Starts a bounded <see cref="PeriodicTimer"/> loop polling incremental job events.</summary>
    /// <param name="jobId">Target job identifier.</param>
    /// <param name="initialCursor">Starting event index cursor.</param>
    private void StartWatchingJobFeed(string jobId, int initialCursor = 0)
    {
        StopWatchingJobFeed();
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(MaxFeedWatchMinutes));
        _feedWatchCts = cts;
        _ = PollJobFeedLoopAsync(jobId, initialCursor, cts.Token);
    }

    /// <summary>Stops any active feed polling loop.</summary>
    private void StopWatchingJobFeed()
    {
        if (_feedWatchCts is not { } existing)
        {
            return;
        }

        _feedWatchCts = null;
        existing.Cancel();
        existing.Dispose();
    }

    /// <summary>Polls <c>/api/reviews/{jobId}/feed</c> until the job reaches a terminal or approval-gate stage.</summary>
    /// <param name="jobId">Target job identifier.</param>
    /// <param name="cursor">Starting event index.</param>
    /// <param name="cancellationToken">Loop cancellation token.</param>
    /// <returns>A task representing the background polling loop.</returns>
    private async Task PollJobFeedLoopAsync(string jobId, int cursor, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(FeedPollInterval);
            var nextCursor = cursor;

            while (!cancellationToken.IsCancellationRequested)
            {
                var slice = await _api.GetReviewFeedAsync(jobId, nextCursor, cancellationToken).ConfigureAwait(false);
                SelectedJob = slice.Summary;

                if (slice.Events.Count > 0)
                {
                    var combined = new List<ReviewJobEvent>(SelectedJobEvents.Count + slice.Events.Count);
                    combined.AddRange(SelectedJobEvents);
                    combined.AddRange(slice.Events);
                    SelectedJobEvents = combined;
                    nextCursor = slice.NextIndex;
                }

                if (IsTerminalStage(slice.Summary.Stage))
                {
                    RecentJobs = await _api.ListReviewsAsync(cancellationToken).ConfigureAwait(false);
                    if (slice.Summary.Stage == ReviewStage.Completed && !string.IsNullOrWhiteSpace(slice.Summary.VerifiedMarkdown))
                    {
                        ActiveOutputTab = ReviewOutputTab.VerifiedMarkdown;
                    }

                    return;
                }

                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when switching jobs or disposing.
        }
        catch (Exception ex)
        {
            _notifyBanner($"Live feed interrupted: {ex.Message}", true);
        }
    }
}
