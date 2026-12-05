// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tunnels;
using ReactiveUI.Binding.Observables;

namespace PullRequestReviewer.Web.ViewModels;

/// <summary>ReactiveUI view model driving repository typeahead, pull request selection, review dispatch, and live terminal streaming.</summary>
[DebuggerDisplay("ReviewStudioViewModel: Query={SearchQuery}, Runs={Runs.Count}")]
public sealed partial class ReviewStudioViewModel : ReactiveObject, IDisposable
{
    /// <summary>Quiet window in milliseconds before running repository typeahead matching.</summary>
    private const int TypeaheadQuietMilliseconds = 60;

    /// <summary>Maximum number of terminal lines kept in the active run viewport.</summary>
    private const int MaxVisibleLogLines = 600;

    /// <summary>Requester used until the page sets the signed-in user; it can see no runs and no private repositories.</summary>
    private static readonly ReviewRequester SignedOut = ReviewRequester.Guest("signed-out", "signed out");

    /// <summary>Repository catalog service.</summary>
    private readonly RepositoryIndex _repositoryIndex;

    /// <summary>Review run dispatcher.</summary>
    private readonly PullRequestReviewDispatcher _dispatcher;

    /// <summary>Persisted settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Tunnel host service.</summary>
    private readonly TunnelHost _tunnelHost;

    /// <summary>Lifetime subscriptions owned by this view model.</summary>
    private readonly MultipleDisposable _subscriptions = [];

    /// <summary>Switches output subscriptions whenever <see cref="SelectedRun"/> changes.</summary>
    private readonly SwapDisposable _selectedRunSubscription = new();

    /// <summary>Synchronizes <see cref="_logBuffer"/> mutations from background process readers.</summary>
    private readonly Lock _logLock = new();

    /// <summary>Mutable buffer backing <see cref="LiveLogLines"/> snapshots.</summary>
    private readonly List<string> _logBuffer = [];

    /// <summary>
    /// Guards the run list and selection. Run updates arrive on the dispatcher's threads while the page can change who is
    /// signed in, so a check against one requester must not be applied after the requester has changed.
    /// </summary>
    private readonly Lock _selectionLock = new();

    /// <summary>Latest unfiltered run list from the dispatcher.</summary>
    private IReadOnlyList<ReviewRun> _allRuns = [];

    /// <summary>Latest unfiltered repository matches.</summary>
    private IReadOnlyList<GitHubRepository> _allMatches = [];

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewStudioViewModel"/> class.</summary>
    /// <param name="repositoryIndex">Repository catalog service.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    private ReviewStudioViewModel(
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        ReviewerSettingsStore settingsStore,
        TunnelHost tunnelHost)
    {
        _repositoryIndex = repositoryIndex;
        _dispatcher = dispatcher;
        _settingsStore = settingsStore;
        _tunnelHost = tunnelHost;

        var initialSettings = settingsStore.Current;
        AllowedOwners = initialSettings.AllowedOwners;
        ActiveAgentKind = initialSettings.Agent.Kind;
        TunnelStatus = tunnelHost.Current;
    }

    /// <summary>Gets a value indicating whether the current user is the machine owner.</summary>
    public bool IsOwner => Requester.IsOwner;

    /// <summary>Gets or sets who is using this view. It decides which runs and repositories show, and whose name goes on new reviews.</summary>
    [Reactive]
    public partial ReviewRequester Requester { get; set; } = SignedOut;

    /// <summary>Gets or sets the search query, <c>owner/repo#42</c> shorthand, or GitHub pull request URL.</summary>
    [Reactive]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional owner filter chip.</summary>
    [Reactive]
    public partial string? SelectedOwner { get; set; }

    /// <summary>Gets or sets the currently selected GitHub repository.</summary>
    [Reactive]
    public partial GitHubRepository? SelectedRepository { get; set; }

    /// <summary>Gets or sets the currently selected open pull request.</summary>
    [Reactive]
    public partial GitHubPullRequest? SelectedPullRequest { get; set; }

    /// <summary>Gets or sets an explicit pull request number typed for <see cref="SelectedRepository"/>.</summary>
    [Reactive]
    public partial string ManualPullNumber { get; set; } = string.Empty;

    /// <summary>Gets or sets a direct <see cref="PullRequestTarget"/> parsed from <see cref="SearchQuery"/>.</summary>
    [Reactive]
    public partial PullRequestTarget? DirectTarget { get; set; }

    /// <summary>Gets or sets the ranked repository matches from the reactive typeahead pipeline.</summary>
    [Reactive]
    public partial IReadOnlyList<GitHubRepository> MatchingRepositories { get; set; } = [];

    /// <summary>Gets or sets the open pull requests loaded for <see cref="SelectedRepository"/>.</summary>
    [Reactive]
    public partial IReadOnlyList<GitHubPullRequest> OpenPullRequests { get; set; } = [];

    /// <summary>Gets or sets the active and recent review runs.</summary>
    [Reactive]
    public partial IReadOnlyList<ReviewRun> Runs { get; set; } = [];

    /// <summary>Gets or sets the review run currently displayed in the live terminal pane.</summary>
    [Reactive]
    public partial ReviewRun? SelectedRun { get; set; }

    /// <summary>Gets or sets the live terminal output lines for <see cref="SelectedRun"/>.</summary>
    [Reactive]
    public partial IReadOnlyList<string> LiveLogLines { get; set; } = [];

    /// <summary>Gets or sets the configured GitHub owners.</summary>
    [Reactive]
    public partial IReadOnlyList<string> AllowedOwners { get; set; } = [];

    /// <summary>Gets or sets the active coding agent kind.</summary>
    [Reactive]
    public partial AgentKind ActiveAgentKind { get; set; }

    /// <summary>Gets or sets the current tunnel sharing status.</summary>
    [Reactive]
    public partial TunnelStatus TunnelStatus { get; set; } = TunnelStatus.Closed;

    /// <summary>Gets or sets a transient status or error message.</summary>
    [Reactive]
    public partial string? StatusMessage { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="StatusMessage"/> represents an error.</summary>
    [Reactive]
    public partial bool IsError { get; set; }

    /// <summary>Gets or sets a value indicating whether a GitHub catalog or pull request fetch is running.</summary>
    [Reactive]
    public partial bool IsBusy { get; set; }

    /// <summary>Gets or sets a value indicating whether a concrete pull request target is ready to review.</summary>
    [Reactive]
    public partial bool CanStartReview { get; set; }

    /// <summary>Gets the command that synchronizes allowed repositories from GitHub.</summary>
    public ReactiveCommand<RxVoid, IReadOnlyList<GitHubRepository>> SyncRepositoriesCommand { get; private set; } = null!;

    /// <summary>Gets the command that selects a repository and loads its open pull requests.</summary>
    public ReactiveCommand<GitHubRepository, IReadOnlyList<GitHubPullRequest>> SelectRepositoryCommand { get; private set; } = null!;

    /// <summary>Gets the command that selects an open pull request row.</summary>
    public ReactiveCommand<GitHubPullRequest, RxVoid> SelectPullRequestCommand { get; private set; } = null!;

    /// <summary>Gets the command that dispatches the configured coding agent to review the selected pull request.</summary>
    public ReactiveCommand<RxVoid, ReviewRun?> StartReviewCommand { get; private set; } = null!;

    /// <summary>Gets the command that cancels an in-flight review run by ID.</summary>
    public ReactiveCommand<string, bool> CancelReviewCommand { get; private set; } = null!;

    /// <summary>Gets the command that switches the terminal pane to a specific <see cref="ReviewRun"/>.</summary>
    public ReactiveCommand<ReviewRun, RxVoid> SelectRunCommand { get; private set; } = null!;

    /// <summary>Creates and wires a <see cref="ReviewStudioViewModel"/> instance.</summary>
    /// <param name="repositoryIndex">Repository catalog service.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <returns>Initialized view model with active reactive pipelines.</returns>
    public static ReviewStudioViewModel Create(
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        ReviewerSettingsStore settingsStore,
        TunnelHost tunnelHost)
    {
        ArgumentNullException.ThrowIfNull(repositoryIndex);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(tunnelHost);

        var vm = new ReviewStudioViewModel(repositoryIndex, dispatcher, settingsStore, tunnelHost);
        vm.WireReactivePipelines();
        return vm;
    }

    /// <summary>Resolves the <see cref="PullRequestTarget"/> currently specified by the UI state, if any.</summary>
    /// <returns>Concrete target or <see langword="null"/>.</returns>
    public PullRequestTarget? ResolveSelectedTarget()
    {
        if (DirectTarget is { } direct)
        {
            return direct;
        }

        if (SelectedRepository is not { } repo)
        {
            return null;
        }

        if (SelectedPullRequest is { } selectedPr)
        {
            return new(repo.Owner.Login, repo.Name, selectedPr.Number);
        }

        return int.TryParse(ManualPullNumber.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var manualNumber) && manualNumber > 0
            ? new(repo.Owner.Login, repo.Name, manualNumber)
            : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _selectedRunSubscription.Dispose();
        _subscriptions.Dispose();
    }

    /// <summary>Computes whether a pull request target can be resolved from the tuple of selection values.</summary>
    /// <param name="direct">Direct shorthand or URL target.</param>
    /// <param name="repo">Selected repository.</param>
    /// <param name="pr">Selected pull request.</param>
    /// <param name="manualText">Manual pull request number text.</param>
    /// <returns><see langword="true"/> when a valid pull request target is ready.</returns>
    private static bool CanResolveTarget(
        PullRequestTarget? direct,
        GitHubRepository? repo,
        GitHubPullRequest? pr,
        string manualText)
    {
        if (direct is not null)
        {
            return true;
        }

        if (repo is null)
        {
            return false;
        }

        return pr is not null
            || (int.TryParse(manualText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var num) && num > 0);
    }

    /// <summary>Watches one property: its value now, then its new value after each change, skipping repeats.</summary>
    /// <typeparam name="T">Property type.</typeparam>
    /// <param name="propertyName">Property name, as raised in change notifications.</param>
    /// <param name="read">Reads the property.</param>
    /// <returns>Observable of the property's values.</returns>
    private PropertyObservable<T> Watch<T>(string propertyName, Func<ReviewStudioViewModel, T> read) =>
        new(this, propertyName, source => read((ReviewStudioViewModel)source), distinctUntilChanged: true);

    /// <summary>Wires commands and observable subscriptions after object construction completes.</summary>
    private void WireReactivePipelines()
    {
        var queryStream = CombineLatestObservable.Create(
            Watch(nameof(SearchQuery), static x => x.SearchQuery),
            Watch(nameof(SelectedOwner), static x => x.SelectedOwner),
            static (q, owner) => (Query: q ?? string.Empty, Owner: owner));

        _subscriptions.Add(_repositoryIndex
            .CreateTypeaheadStream(queryStream, TimeSpan.FromMilliseconds(TypeaheadQuietMilliseconds))
            .Subscribe(repos =>
            {
                _allMatches = repos;
                MatchingRepositories = FilterRepositories(repos);
            }));

        _subscriptions.Add(Watch(nameof(Requester), static x => x.Requester).Subscribe(_ =>
        {
            MatchingRepositories = FilterRepositories(_allMatches);
            lock (_selectionLock)
            {
                ApplyRuns(_allRuns);
            }

            this.RaisePropertyChanged(nameof(IsOwner));
        }));

        _subscriptions.Add(Watch(nameof(SearchQuery), static x => x.SearchQuery)
            .Subscribe(q => DirectTarget = RepositoryMatcher.TryParsePullRequest(q, out var parsed) ? parsed : null));

        var canStartStream = CombineLatestObservable.Create(
                Watch(nameof(DirectTarget), static x => x.DirectTarget),
                Watch(nameof(SelectedRepository), static x => x.SelectedRepository),
                Watch(nameof(SelectedPullRequest), static x => x.SelectedPullRequest),
                Watch(nameof(ManualPullNumber), static x => x.ManualPullNumber),
                CanResolveTarget)
            .DistinctUntilChanged();

        _subscriptions.Add(canStartStream.Subscribe(ready => CanStartReview = ready));

        WireCommands(canStartStream);
        WireServiceStreams();
    }

    /// <summary>Creates the view model's <see cref="ReactiveCommand{TParam, TResult}"/> instances.</summary>
    /// <param name="canStartStream">Observable gating review execution.</param>
    private void WireCommands(IObservable<bool> canStartStream)
    {
        // Only the owner may spend GitHub API calls on a full sync; collaborators see the owner's last sync.
        SyncRepositoriesCommand = ReactiveCommand.CreateFromTask(SyncRepositoriesCoreAsync, Watch(nameof(IsOwner), static x => x.IsOwner));
        SelectRepositoryCommand = ReactiveCommand.CreateFromTask<GitHubRepository, IReadOnlyList<GitHubPullRequest>>(SelectRepositoryCoreAsync);
        SelectPullRequestCommand = ReactiveCommand.Create<GitHubPullRequest>(pr =>
        {
            SelectedPullRequest = pr;
            ManualPullNumber = pr.Number.ToString(CultureInfo.InvariantCulture);
        });
        StartReviewCommand = ReactiveCommand.Create(StartReviewCore, canStartStream);
        CancelReviewCommand = ReactiveCommand.Create<string, bool>(runId => _dispatcher.Cancel(runId, Requester));
        SelectRunCommand = ReactiveCommand.Create<ReviewRun>(SelectRunCore);

        _subscriptions.Add(SyncRepositoriesCommand);
        _subscriptions.Add(SelectRepositoryCommand);
        _subscriptions.Add(SelectPullRequestCommand);
        _subscriptions.Add(StartReviewCommand);
        _subscriptions.Add(CancelReviewCommand);
        _subscriptions.Add(SelectRunCommand);
    }

    /// <summary>Subscribes to repository, settings, tunnel, and run streams.</summary>
    private void WireServiceStreams()
    {
        _subscriptions.Add(_settingsStore.Changed.Subscribe(settings =>
        {
            AllowedOwners = settings.AllowedOwners;
            ActiveAgentKind = settings.Agent.Kind;
        }));

        _subscriptions.Add(_tunnelHost.Status.Subscribe(status => TunnelStatus = status));

        _subscriptions.Add(Watch(nameof(SelectedRun), static x => x.SelectedRun).Subscribe(AttachSelectedRunStream));
        _subscriptions.Add(_dispatcher.Runs.Subscribe(ApplyRuns));
        _subscriptions.Add(_dispatcher.RunUpdated.Subscribe(_ => this.RaisePropertyChanged(nameof(Runs))));
    }

    /// <summary>Shows only the runs <see cref="Requester"/> may see, and drops a selection they may not.</summary>
    /// <param name="runs">All runs, newest first.</param>
    private void ApplyRuns(IReadOnlyList<ReviewRun> runs)
    {
        lock (_selectionLock)
        {
            _allRuns = runs;
            var visible = PullRequestReviewDispatcher.FilterVisibleRuns(runs, Requester);
            Runs = visible;

            if (SelectedRun is { } selected && !Requester.CanAccess(selected))
            {
                SelectedRun = null;
            }

            if (SelectedRun is null && visible.Count > 0)
            {
                SelectedRun = visible[0];
            }
        }
    }

    /// <summary>Selects <paramref name="run"/> when <see cref="Requester"/> may see it.</summary>
    /// <param name="run">Run to select.</param>
    private void SelectRunCore(ReviewRun run)
    {
        lock (_selectionLock)
        {
            if (Requester.CanAccess(run))
            {
                SelectedRun = run;
            }
        }
    }

    /// <summary>Hides private repositories from collaborators unless the owner allows them.</summary>
    /// <param name="repositories">Matching repositories.</param>
    /// <returns>Repositories <see cref="Requester"/> may pick.</returns>
    private IReadOnlyList<GitHubRepository> FilterRepositories(IReadOnlyList<GitHubRepository> repositories)
    {
        if (Requester.IsOwner || _settingsStore.Current.AllowGuestPrivateRepositories)
        {
            return repositories;
        }

        var visible = new List<GitHubRepository>(repositories.Count);
        foreach (var repository in repositories)
        {
            if (!repository.IsPrivate)
            {
                visible.Add(repository);
            }
        }

        return visible;
    }

    /// <summary>Switches <see cref="LiveLogLines"/> to stream output from <paramref name="run"/>.</summary>
    /// <param name="run">Selected run or <see langword="null"/>.</param>
    private void AttachSelectedRunStream(ReviewRun? run)
    {
        lock (_logLock)
        {
            _logBuffer.Clear();
            LiveLogLines = [];
        }

        if (run is null)
        {
            _selectedRunSubscription.Disposable = EmptyDisposable.Instance;
            return;
        }

        var runSubs = new MultipleDisposable(
            run.OutputLines.Subscribe(AppendLogLine),
            run.StatusChanged.Subscribe(_ => this.RaisePropertyChanged(nameof(SelectedRun))));

        _selectedRunSubscription.Disposable = runSubs;
    }

    /// <summary>Appends one terminal line and publishes a thread-safe snapshot.</summary>
    /// <param name="line">Output line.</param>
    private void AppendLogLine(string line)
    {
        IReadOnlyList<string> snapshot;
        lock (_logLock)
        {
            if (_logBuffer.Count >= MaxVisibleLogLines)
            {
                _logBuffer.RemoveAt(0);
            }

            _logBuffer.Add(line);
            snapshot = [.. _logBuffer];
        }

        LiveLogLines = snapshot;
    }

    /// <summary>Synchronizes repositories for allowed GitHub owners.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Indexed repositories.</returns>
    private async Task<IReadOnlyList<GitHubRepository>> SyncRepositoriesCoreAsync(CancellationToken cancellationToken)
    {
        if (!Requester.IsOwner)
        {
            return _repositoryIndex.Current;
        }

        IsBusy = true;
        IsError = false;
        StatusMessage = "Syncing repositories from GitHub...";
        try
        {
            var repos = await _repositoryIndex.SyncAsync(cancellationToken).ConfigureAwait(false);
            StatusMessage = $"Indexed {repos.Count} allowed repositories.";
            return repos;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IsError = true;
            StatusMessage = $"GitHub sync failed: {ex.Message}";
            return _repositoryIndex.Current;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Selects <paramref name="repository"/> and fetches its open pull requests.</summary>
    /// <param name="repository">Selected repository.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Open pull requests for <paramref name="repository"/>.</returns>
    private async Task<IReadOnlyList<GitHubPullRequest>> SelectRepositoryCoreAsync(
        GitHubRepository repository,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        SelectedRepository = repository;
        SelectedPullRequest = null;
        ManualPullNumber = string.Empty;
        IsBusy = true;
        IsError = false;
        StatusMessage = $"Loading open pull requests for {repository.FullName}...";

        try
        {
            var pulls = await _repositoryIndex
                .GetOpenPullRequestsAsync(repository.Owner.Login, repository.Name, cancellationToken)
                .ConfigureAwait(false);
            OpenPullRequests = pulls;
            SelectedPullRequest = pulls.Count > 0 ? pulls[0] : null;
            StatusMessage = pulls.Count == 0
                ? $"No open pull requests in {repository.FullName}. Enter a PR number if needed."
                : $"Loaded {pulls.Count} open pull request(s) for {repository.FullName}.";
            return pulls;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OpenPullRequests = [];
            IsError = true;
            StatusMessage = $"Failed to load pull requests: {ex.Message}";
            return [];
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Dispatches the selected pull request to <see cref="PullRequestReviewDispatcher"/>.</summary>
    /// <returns>Started <see cref="ReviewRun"/>, or <see langword="null"/> on validation error.</returns>
    private ReviewRun? StartReviewCore()
    {
        var target = ResolveSelectedTarget();
        if (target is null)
        {
            IsError = true;
            StatusMessage = "Select an open pull request or enter owner/repo#number.";
            return null;
        }

        try
        {
            IsError = false;
            var run = _dispatcher.Dispatch(target, Requester);
            SelectRunCore(run);
            StatusMessage = $"Started a {run.AgentKind} review of {target.RepoSlug}#{target.PullNumber}.";
            return run;
        }
        catch (Exception ex)
        {
            IsError = true;
            StatusMessage = ex.Message;
            return null;
        }
    }
}
