// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Agents;

/// <summary>Checks out pull requests into temporary folders and dispatches the selected <see cref="ICodingAgent"/>.</summary>
[DebuggerDisplay("PullRequestReviewDispatcher: Runs={CurrentRuns.Count}")]
public sealed class PullRequestReviewDispatcher : IDisposable
{
    /// <summary>Default maximum concurrent review processes.</summary>
    private const int MaxConcurrency = 2;

    /// <summary>Character length of the random run identifier suffix.</summary>
    private const int RunIdSuffixLength = 8;

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _processRunner;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Registered coding agents keyed by <see cref="AgentKind"/>.</summary>
    private readonly Dictionary<AgentKind, ICodingAgent> _agents;

    /// <summary>Limits concurrent local checkouts and agent runs.</summary>
    private readonly SemaphoreSlim _concurrencyGate = new(MaxConcurrency, MaxConcurrency);

    /// <summary>Active and recent runs keyed by identifier.</summary>
    private readonly ConcurrentDictionary<string, ReviewRun> _runsById = new(StringComparer.Ordinal);

    /// <summary>Replays the ordered list of runs to UI subscribers.</summary>
    private readonly BehaviorSignal<IReadOnlyList<ReviewRun>> _runs = new([]);

    /// <summary>Broadcasts individual run state changes.</summary>
    private readonly SerializedSignal<ReviewRun> _runUpdated = Signal.Serialized<ReviewRun>();

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="PullRequestReviewDispatcher"/> class with built-in agents and <see cref="TimeProvider.System"/>.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    public PullRequestReviewDispatcher(
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner)
        : this(settingsStore, processRunner, agents: null, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PullRequestReviewDispatcher"/> class.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="agents">Registered coding agents; when null, registers the built-in Claude, Codex and Antigravity agents.</param>
    /// <param name="timeProvider">Clock provider.</param>
    public PullRequestReviewDispatcher(
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner,
        IEnumerable<ICodingAgent>? agents,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _settingsStore = settingsStore;
        _processRunner = processRunner;
        _timeProvider = timeProvider;
        _agents = BuildAgentMap(agents ?? CreateBuiltInAgents());
    }

    /// <summary>Gets the current ordered list of review runs (newest first).</summary>
    public IReadOnlyList<ReviewRun> CurrentRuns => _runs.Value;

    /// <summary>Gets an observable stream emitting the ordered list of review runs whenever a run is added or changes state.</summary>
    public IObservable<IReadOnlyList<ReviewRun>> Runs => _runs;

    /// <summary>Gets an observable stream emitting each <see cref="ReviewRun"/> whenever its status transitions.</summary>
    public IObservable<ReviewRun> RunUpdated => _runUpdated;

    /// <summary>Creates the built-in <see cref="ICodingAgent"/> providers.</summary>
    /// <returns>Built-in coding agents.</returns>
    public static IReadOnlyList<ICodingAgent> CreateBuiltInAgents() =>
    [
        new ClaudeCodeAgent(),
        new CodexAgent(),
        new AntigravityAgent(),
    ];

    /// <summary>Checks whether <paramref name="kind"/> is installed on the host machine.</summary>
    /// <param name="kind">Agent family.</param>
    /// <param name="settings">Agent settings.</param>
    /// <returns><see langword="true"/> when installed; otherwise <see langword="false"/>.</returns>
    public bool IsAgentInstalled(AgentKind kind, AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return _agents.TryGetValue(kind, out var agent) && agent.IsInstalled(settings);
    }

    /// <summary>Validates <paramref name="target"/> against <see cref="ReviewerSettings.AllowedOwners"/> and dispatches an asynchronous review run for the local owner.</summary>
    /// <param name="target">Pull request to review.</param>
    /// <returns>Started <see cref="ReviewRun"/>.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when <paramref name="target"/> belongs to an unconfigured owner.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no <see cref="ICodingAgent"/> is registered for the configured kind.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReviewRun Dispatch(PullRequestTarget target) =>
        Dispatch(target, "owner");

    /// <summary>Validates <paramref name="target"/> against <see cref="ReviewerSettings.AllowedOwners"/> and dispatches an asynchronous review run.</summary>
    /// <param name="target">Pull request to review.</param>
    /// <param name="triggeredBy">Caller label.</param>
    /// <returns>Started <see cref="ReviewRun"/> with live <see cref="ReviewRun.OutputLines"/> and <see cref="ReviewRun.StatusChanged"/> observables.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="target"/> contains invalid GitHub identifiers.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <see cref="PullRequestTarget.PullNumber"/> is not positive.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when <paramref name="target"/> belongs to an unconfigured owner.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no <see cref="ICodingAgent"/> is registered for the configured kind.</exception>
    public ReviewRun Dispatch(PullRequestTarget target, string triggeredBy)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(target);
        target.EnsureValid();
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);

        var settings = _settingsStore.Current;
        if (!settings.IsOwnerAllowed(target.Owner))
        {
            throw new UnauthorizedAccessException($"Owner '{target.Owner}' is not in AllowedOwners.");
        }

        if (!_agents.TryGetValue(settings.Agent.Kind, out var agent))
        {
            throw new InvalidOperationException($"No coding agent provider is registered for '{settings.Agent.Kind}'.");
        }

        var now = _timeProvider.GetUtcNow();
        var runId = string.Create(CultureInfo.InvariantCulture, $"{target.Owner}-{target.Repository}-pr{target.PullNumber}-{Guid.NewGuid().ToString("N")[..RunIdSuffixLength]}");
        var run = new ReviewRun(runId, target, agent.Kind, triggeredBy.Trim(), now);

        _runsById[runId] = run;
        PublishRunSnapshot(run);

        run.Completion = ExecuteRunAsync(run, agent, settings);
        return run;
    }

    /// <summary>Cancels an active review run by identifier.</summary>
    /// <param name="runId">Run identifier.</param>
    /// <returns><see langword="true"/> when found and signalled; otherwise <see langword="false"/>.</returns>
    public bool Cancel(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        if (!_runsById.TryGetValue(runId, out var run))
        {
            return false;
        }

        run.Cancel();
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var pair in _runsById)
        {
            pair.Value.Dispose();
        }

        _runs.Dispose();
        _runUpdated.Dispose();
        _concurrencyGate.Dispose();
    }

    /// <summary>Indexes <paramref name="providers"/> by <see cref="ICodingAgent.Kind"/>.</summary>
    /// <param name="providers">Agent providers.</param>
    /// <returns>Lookup dictionary.</returns>
    private static Dictionary<AgentKind, ICodingAgent> BuildAgentMap(IEnumerable<ICodingAgent> providers)
    {
        var map = new Dictionary<AgentKind, ICodingAgent>();
        foreach (var provider in providers)
        {
            map[provider.Kind] = provider;
        }

        return map;
    }

    /// <summary>Checks out the PR into a temporary folder, runs the agent, and deletes the temporary folder on exit.</summary>
    /// <param name="run">Active review run.</param>
    /// <param name="agent">Selected coding agent.</param>
    /// <param name="settings">Settings snapshot.</param>
    /// <returns>A task representing the background execution.</returns>
    private async Task ExecuteRunAsync(ReviewRun run, ICodingAgent agent, ReviewerSettings settings)
    {
        var ct = run.CancellationToken;
        var acquired = false;
        string? tempDir = null;

        try
        {
            await _concurrencyGate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;

            run.MarkRunning();
            PublishRunSnapshot(run);
            run.AppendLine($"[PullRequestReviewer] Checking out {run.Target.RepoSlug}#{run.Target.PullNumber}...");

            var token = await GitHubClientHelpers.ResolveTokenAsync(settings, _processRunner, ct).ConfigureAwait(false);
            var env = CliProcessHelpers.BuildGitEnvironment(token);

            tempDir = await GitCheckoutHelpers
                .CheckoutPullRequestAsync(_processRunner, settings, run.Target, env, run.LineObserver, ct)
                .ConfigureAwait(false);

            run.AppendLine($"[PullRequestReviewer] Dispatched {agent.DisplayName} in {tempDir}");
            var prompt = ReviewPromptHelpers.BuildReviewPrompt(run.Target.Owner, run.Target.Repository, run.Target.PullNumber);
            var spec = agent.CreateReviewProcess(tempDir, prompt, settings.Agent, env);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(Math.Max(1, settings.Agent.TimeoutMinutes)));

            var result = await _processRunner.RunAsync(spec, run.LineObserver, timeoutCts.Token).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                var failureMessage = $"{agent.DisplayName} exited with code {result.ExitCode}: {result.StandardError.Trim()}";
                run.AppendLine($"[PullRequestReviewer] Error: {failureMessage}");
                run.MarkFinished(ReviewRunStatus.Failed, _timeProvider.GetUtcNow(), failureMessage);
                PublishRunSnapshot(run);
                return;
            }

            run.AppendLine($"[PullRequestReviewer] {agent.DisplayName} finished reviewing {run.Target.RepoSlug}#{run.Target.PullNumber}.");
            run.MarkFinished(ReviewRunStatus.Completed, _timeProvider.GetUtcNow());
            PublishRunSnapshot(run);
        }
        catch (OperationCanceledException)
        {
            run.AppendLine("[PullRequestReviewer] Review cancelled.");
            run.MarkFinished(ReviewRunStatus.Canceled, _timeProvider.GetUtcNow(), "Cancelled.");
            PublishRunSnapshot(run);
        }
        catch (Exception ex)
        {
            run.AppendLine($"[PullRequestReviewer] Error: {ex.Message}");
            run.MarkFinished(ReviewRunStatus.Failed, _timeProvider.GetUtcNow(), ex.Message);
            PublishRunSnapshot(run);
        }
        finally
        {
            GitCheckoutHelpers.DeleteDirectoryBestEffort(tempDir);
            if (acquired)
            {
                ReleaseGateSafe();
            }
        }
    }

    /// <summary>Publishes updated run collections and status notifications to reactive subscribers.</summary>
    /// <param name="changedRun">Run that transitioned.</param>
    private void PublishRunSnapshot(ReviewRun changedRun)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var list = new List<ReviewRun>(_runsById.Values);
        list.Sort(static (a, b) => b.StartedAt.CompareTo(a.StartedAt));
        _runs.OnNext(list);
        _runUpdated.OnNext(changedRun);
    }

    /// <summary>Releases <see cref="_concurrencyGate"/> safely when racing with disposal.</summary>
    private void ReleaseGateSafe()
    {
        try
        {
            _ = _concurrencyGate.Release();
        }
        catch (ObjectDisposedException)
        {
            // Dispatcher disposed while run was unwinding.
        }
    }
}
