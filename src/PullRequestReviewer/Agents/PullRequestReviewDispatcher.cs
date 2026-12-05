// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Agents;

/// <summary>Checks out pull requests into private temporary folders, runs a read-only agent and posts its comment-only review.</summary>
[DebuggerDisplay("PullRequestReviewDispatcher: Runs={CurrentRuns.Count}")]
public sealed class PullRequestReviewDispatcher : IDisposable
{
    /// <summary>Maximum concurrent review processes.</summary>
    private const int MaxConcurrency = 2;

    /// <summary>Character length of the random run identifier suffix.</summary>
    private const int RunIdSuffixLength = 8;

    /// <summary>Most queued or running reviews one collaborator may have.</summary>
    private const int MaxActiveRunsPerGuest = 1;

    /// <summary>Most reviews one collaborator may start in <see cref="GuestQuotaWindow"/>.</summary>
    private const int MaxRunsPerGuestPerWindow = 20;

    /// <summary>Most queued or running collaborator reviews across all collaborators.</summary>
    private const int MaxActiveGuestRuns = 6;

    /// <summary>Most finished runs kept in memory for the run list.</summary>
    private const int MaxRetainedFinishedRuns = 50;

    /// <summary>Characters of the commit SHA shown in the run log.</summary>
    private const int ShortShaLength = 12;

    /// <summary>File the agent writes its final answer to when it supports it.</summary>
    private const string ReviewOutputFileName = "review.md";

    /// <summary>File holding the review body passed to <c>gh api</c>.</summary>
    private const string ReviewBodyFileName = "review-body.md";

    /// <summary>Window for <see cref="MaxRunsPerGuestPerWindow"/>.</summary>
    private static readonly TimeSpan GuestQuotaWindow = TimeSpan.FromDays(1);

    /// <summary>Longest wait for removing an agent container after a run.</summary>
    private static readonly TimeSpan ContainerCleanupTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _processRunner;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Optional security audit log.</summary>
    private readonly SecurityAuditLog? _auditLog;

    /// <summary>Registered coding agents keyed by <see cref="AgentKind"/>.</summary>
    private readonly Dictionary<AgentKind, ICodingAgent> _agents;

    /// <summary>Limits concurrent local checkouts and agent runs.</summary>
    private readonly SemaphoreSlim _concurrencyGate = new(MaxConcurrency, MaxConcurrency);

    /// <summary>Active and recent runs keyed by identifier.</summary>
    private readonly ConcurrentDictionary<string, ReviewRun> _runsById = new(StringComparer.Ordinal);

    /// <summary>Start times of recent collaborator runs keyed by requester ID, for the daily limit.</summary>
    private readonly Dictionary<string, List<DateTimeOffset>> _guestStarts = [with(StringComparer.Ordinal)];

    /// <summary>Serializes limit checks so two requests cannot both take the last slot.</summary>
    private readonly Lock _admissionLock = new();

    /// <summary>Replays the ordered list of runs to UI subscribers.</summary>
    private readonly BehaviorSignal<IReadOnlyList<ReviewRun>> _runs = new([]);

    /// <summary>Broadcasts individual run state changes.</summary>
    private readonly SerializedSignal<ReviewRun> _runUpdated = Signal.Serialized<ReviewRun>();

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>
    /// Holders of <see cref="_concurrencyGate"/>: the dispatcher itself plus each executing run. The last one to let go
    /// disposes it, so disposing the dispatcher never pulls the gate out from under a run that is still waiting or unwinding.
    /// </summary>
    private int _gateHolders = 1;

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
        : this(settingsStore, processRunner, agents, timeProvider, auditLog: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PullRequestReviewDispatcher"/> class that records every request in <paramref name="auditLog"/>.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="agents">Registered coding agents; when null, registers the built-in Claude, Codex and Antigravity agents.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <param name="auditLog">Optional security audit log.</param>
    public PullRequestReviewDispatcher(
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner,
        IEnumerable<ICodingAgent>? agents,
        TimeProvider timeProvider,
        SecurityAuditLog? auditLog)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _settingsStore = settingsStore;
        _processRunner = processRunner;
        _timeProvider = timeProvider;
        _auditLog = auditLog;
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

    /// <summary>Lists the runs <paramref name="requester"/> may see, newest first.</summary>
    /// <param name="runs">Run snapshot.</param>
    /// <param name="requester">Viewer.</param>
    /// <returns>All runs for the owner; only their own runs for a collaborator.</returns>
    public static IReadOnlyList<ReviewRun> FilterVisibleRuns(IReadOnlyList<ReviewRun> runs, ReviewRequester requester)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(requester);
        if (requester.IsOwner)
        {
            return runs;
        }

        var visible = new List<ReviewRun>();
        foreach (var run in runs)
        {
            if (requester.CanAccess(run))
            {
                visible.Add(run);
            }
        }

        return visible;
    }

    /// <summary>Checks whether <paramref name="kind"/> can run: its CLI on the host, or the container CLI when it runs in a container.</summary>
    /// <param name="kind">Agent family.</param>
    /// <param name="settings">Agent settings.</param>
    /// <returns><see langword="true"/> when installed; otherwise <see langword="false"/>.</returns>
    public bool IsAgentInstalled(AgentKind kind, AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!_agents.TryGetValue(kind, out var agent))
        {
            return false;
        }

        // The image is checked when the run starts; here only the container CLI must exist on this machine.
        return settings.RunsInContainer
            ? CliProcessHelpers.FindExecutable(settings.Container!.Engine, settings.Container.Engine) is not null
            : agent.IsInstalled(settings);
    }

    /// <summary>Dispatches a review requested by the machine owner.</summary>
    /// <param name="target">Pull request to review.</param>
    /// <returns>Started <see cref="ReviewRun"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReviewRun Dispatch(PullRequestTarget target) => Dispatch(target, ReviewRequester.Owner);

    /// <summary>Validates <paramref name="target"/>, applies collaborator limits and dispatches an asynchronous review run.</summary>
    /// <param name="target">Pull request to review.</param>
    /// <param name="requester">Who asked for the review.</param>
    /// <returns>Started <see cref="ReviewRun"/> with live <see cref="ReviewRun.OutputLines"/> and <see cref="ReviewRun.StatusChanged"/> observables.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="target"/> contains invalid GitHub identifiers.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when <paramref name="target"/> belongs to an owner that is not allowed.</exception>
    /// <exception cref="ReviewLimitException">Thrown when a collaborator has reached a review limit.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no <see cref="ICodingAgent"/> is registered for the configured kind.</exception>
    public ReviewRun Dispatch(PullRequestTarget target, ReviewRequester requester)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(requester);

        ReviewRun run;
        ICodingAgent agent;
        ReviewerSettings settings;
        try
        {
            target.EnsureValid();
            settings = _settingsStore.Current;
            if (!settings.IsRepositoryAllowed(target.Owner, target.Repository))
            {
                throw new UnauthorizedAccessException($"{target.RepoSlug} is not in the allowed organisations or repositories.");
            }

            agent = _agents.TryGetValue(settings.Agent.Kind, out var found)
                ? found
                : throw new InvalidOperationException($"No coding agent provider is registered for '{settings.Agent.Kind}'.");

            var now = _timeProvider.GetUtcNow();
            var runId = string.Create(CultureInfo.InvariantCulture, $"{target.Owner}-{target.Repository}-pr{target.PullNumber}-{Guid.NewGuid().ToString("N")[..RunIdSuffixLength]}");
            lock (_admissionLock)
            {
                if (!requester.IsOwner)
                {
                    EnforceGuestLimitsLocked(requester, now);
                }

                run = new(runId, target, agent.Kind, requester, now);
                _runsById[runId] = run;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or InvalidOperationException)
        {
            Audit("review.request", AuditOutcomes.Denied, requester, string.Create(CultureInfo.InvariantCulture, $"{target.RepoSlug}#{target.PullNumber}"), ex.Message);
            throw;
        }

        Audit("review.request", AuditOutcomes.Success, requester, target.HtmlUrl, $"run {run.Id}, agent {agent.Kind}");
        PublishRunSnapshot(run);
        run.Completion = ExecuteRunAsync(run, agent, settings);
        return run;
    }

    /// <summary>Cancels an active review run the requester may access.</summary>
    /// <param name="runId">Run identifier.</param>
    /// <param name="requester">Who asked to cancel.</param>
    /// <returns><see langword="true"/> when found and signalled; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when the dispatcher has been disposed.</exception>
    public bool Cancel(string runId, ReviewRequester requester)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentNullException.ThrowIfNull(requester);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!_runsById.TryGetValue(runId, out var run) || !requester.CanAccess(run))
        {
            Audit("review.cancel", AuditOutcomes.Denied, requester, runId, "Run not found or not owned by the requester.");
            return false;
        }

        Audit("review.cancel", AuditOutcomes.Success, requester, run.Target.HtmlUrl, $"run {run.Id}");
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
        ReleaseGateHold();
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

    /// <summary>Reads the agent's final answer from its output file, falling back to its standard output.</summary>
    /// <param name="outputPath">Output file path.</param>
    /// <param name="result">Agent process result.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Review text.</returns>
    private static async Task<string> ReadAgentReviewAsync(string outputPath, ProcessResult result, CancellationToken cancellationToken)
    {
        if (File.Exists(outputPath))
        {
            var fromFile = await File.ReadAllTextAsync(outputPath, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(fromFile))
            {
                return fromFile;
            }
        }

        return result.StandardOutput;
    }

    /// <summary>Throws when <paramref name="requester"/> has reached a collaborator limit; records the start otherwise.</summary>
    /// <param name="requester">Collaborator.</param>
    /// <param name="now">Current time.</param>
    /// <exception cref="ReviewLimitException">Thrown when a limit is reached.</exception>
    private void EnforceGuestLimitsLocked(ReviewRequester requester, DateTimeOffset now)
    {
        var ownActive = 0;
        var allGuestActive = 0;
        foreach (var (_, existing) in _runsById)
        {
            if (!existing.IsActive || !existing.IsGuestRun)
            {
                continue;
            }

            allGuestActive++;
            if (requester.CanAccess(existing))
            {
                ownActive++;
            }
        }

        if (ownActive >= MaxActiveRunsPerGuest)
        {
            throw new ReviewLimitException("You already have a review in progress. Wait for it to finish before requesting another.");
        }

        if (allGuestActive >= MaxActiveGuestRuns)
        {
            throw new ReviewLimitException("The reviewer is busy. Try again in a few minutes.");
        }

        ref var startsSlot = ref CollectionsMarshal.GetValueRefOrAddDefault(_guestStarts, requester.Id, out _);
        startsSlot ??= [];
        var starts = startsSlot;

        _ = starts.RemoveAll(start => now - start >= GuestQuotaWindow);
        if (starts.Count >= MaxRunsPerGuestPerWindow)
        {
            throw new ReviewLimitException("You have reached today's review limit. Try again tomorrow.");
        }

        starts.Add(now);
    }

    /// <summary>Waits for a slot, runs the review with a timeout and records how the run ended.</summary>
    /// <param name="run">Active review run.</param>
    /// <param name="agent">Selected coding agent.</param>
    /// <param name="settings">Settings snapshot.</param>
    /// <returns>A task representing the background execution.</returns>
    private async Task ExecuteRunAsync(ReviewRun run, ICodingAgent agent, ReviewerSettings settings)
    {
        var ct = run.CancellationToken;
        var acquired = false;
        _ = Interlocked.Increment(ref _gateHolders);

        try
        {
            await _concurrencyGate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;

            run.MarkRunning();
            PublishRunSnapshot(run);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(Math.Max(1, settings.Agent.TimeoutMinutes)));
            await RunReviewAsync(run, agent, settings, timeoutCts.Token).ConfigureAwait(false);
            run.MarkFinished(ReviewRunStatus.Completed, _timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException)
        {
            var reason = ct.IsCancellationRequested ? "Review cancelled." : "Review timed out.";
            run.AppendLine($"[PullRequestReviewer] {reason}");
            AuditRun(run, "review.finished", AuditOutcomes.Info, reason);
            run.MarkFinished(ReviewRunStatus.Canceled, _timeProvider.GetUtcNow(), reason);
        }
        catch (Exception ex)
        {
            run.AppendLine($"[PullRequestReviewer] Error: {ex.Message}");
            AuditRun(run, "review.finished", ex is UnauthorizedAccessException ? AuditOutcomes.Denied : AuditOutcomes.Failure, ex.Message);
            run.MarkFinished(ReviewRunStatus.Failed, _timeProvider.GetUtcNow(), ex.Message);
        }
        finally
        {
            if (acquired)
            {
                _ = _concurrencyGate.Release();
            }

            ReleaseGateHold();

            PruneFinishedRuns();
            PublishRunSnapshot(run);
        }
    }

    /// <summary>Checks the pull request, checks it out, runs the agent read-only, posts its review and deletes the checkout.</summary>
    /// <param name="run">Active review run.</param>
    /// <param name="agent">Selected coding agent.</param>
    /// <param name="settings">Settings snapshot.</param>
    /// <param name="token">Cancellation token including the run timeout.</param>
    /// <returns>A task representing the review.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when a collaborator targets a private repository.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the checkout, the agent or posting the review fails.</exception>
    private async Task RunReviewAsync(ReviewRun run, ICodingAgent agent, ReviewerSettings settings, CancellationToken token)
    {
        var gitHubToken = await GitHubClientHelpers.ResolveTokenAsync(settings, _processRunner, token).ConfigureAwait(false);
        var gitEnv = CliProcessHelpers.BuildGitEnvironment(gitHubToken);
        await EnsureReviewableAsync(run, settings, gitEnv, token).ConfigureAwait(false);

        run.AppendLine($"[PullRequestReviewer] Checking out {run.Target.RepoSlug}#{run.Target.PullNumber}...");
        var checkout = await GitCheckoutHelpers
            .CheckoutPullRequestAsync(_processRunner, settings, run.Target, gitEnv, run.LineObserver, token)
            .ConfigureAwait(false);

        try
        {
            var where = settings.Agent.RunsInContainer ? $"in a {settings.Agent.Container!.Engine} container" : "on this machine";
            run.AppendLine($"[PullRequestReviewer] Reviewing commit {checkout.HeadSha[..ShortShaLength]} with {agent.DisplayName} (read-only, {where})...");
            var (result, outputPath) = settings.Agent.RunsInContainer
                ? await RunAgentInContainerAsync(run, agent, settings.Agent, checkout, token).ConfigureAwait(false)
                : await RunAgentOnHostAsync(run, agent, settings.Agent, checkout, token).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"{agent.DisplayName} exited with code {result.ExitCode}: {result.StandardError.Trim()}");
            }

            var review = await ReadAgentReviewAsync(outputPath, result, token).ConfigureAwait(false);
            var body = ReviewBodyGuard.BuildPostableBody(review, run.TriggeredBy, agent.DisplayName);
            var reviewUrl = await PostReviewAsync(run, checkout, body, gitEnv, token).ConfigureAwait(false);
            if (reviewUrl is not null)
            {
                run.SetReviewUrl(reviewUrl);
            }

            run.AppendLine($"[PullRequestReviewer] Posted a comment review on {run.Target.HtmlUrl}");
            AuditRun(run, "review.posted", AuditOutcomes.Success, $"commit {checkout.HeadSha}, review {reviewUrl}");
        }
        finally
        {
            GitCheckoutHelpers.DeleteDirectoryBestEffort(checkout.RootDirectory);
        }
    }

    /// <summary>Runs the agent directly on this machine.</summary>
    /// <param name="run">Review run.</param>
    /// <param name="agent">Coding agent.</param>
    /// <param name="agentSettings">Agent settings.</param>
    /// <param name="checkout">Checked-out pull request.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The process result and the file the agent may have written its review to.</returns>
    private async Task<(ProcessResult Result, string OutputPath)> RunAgentOnHostAsync(
        ReviewRun run,
        ICodingAgent agent,
        AgentSettings agentSettings,
        PullRequestCheckout checkout,
        CancellationToken token)
    {
        var outputPath = Path.Combine(checkout.RootDirectory, ReviewOutputFileName);
        var request = new AgentReviewRequest(
            checkout.RepositoryDirectory,
            ReviewPromptHelpers.BuildReviewPrompt(run.Target.Owner, run.Target.Repository, run.Target.PullNumber, agentSettings.ReviewInstructions),
            outputPath,
            agentSettings,
            CliProcessHelpers.BuildAgentEnvironment(CliProcessHelpers.ReadCurrentEnvironment()));

        var result = await _processRunner.RunAsync(agent.CreateReviewProcess(request), run.LineObserver, token).ConfigureAwait(false);
        return (result, outputPath);
    }

    /// <summary>Runs the agent in a throw-away container whose only host folder is the checkout, mounted read-only.</summary>
    /// <param name="run">Review run.</param>
    /// <param name="agent">Coding agent.</param>
    /// <param name="agentSettings">Agent settings with container settings.</param>
    /// <param name="checkout">Checked-out pull request.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The process result, and a host path with no file so the review is read from standard output.</returns>
    private async Task<(ProcessResult Result, string OutputPath)> RunAgentInContainerAsync(
        ReviewRun run,
        ICodingAgent agent,
        AgentSettings agentSettings,
        PullRequestCheckout checkout,
        CancellationToken token)
    {
        var container = agentSettings.Container!;

        // Inside the container the agent uses container paths and the image's own binary, never a host override.
        // Any answer file stays in the container's private /tmp; every supported agent also prints it to stdout.
        var request = new AgentReviewRequest(
            AgentContainerCommand.WorkspacePath,
            ReviewPromptHelpers.BuildReviewPrompt(run.Target.Owner, run.Target.Repository, run.Target.PullNumber, agentSettings.ReviewInstructions),
            AgentContainerCommand.ScratchOutputPath,
            agentSettings with { ExecutablePath = null },
            new Dictionary<string, string?>(StringComparer.Ordinal));

        var hostEnvironment = CliProcessHelpers.ReadCurrentEnvironment();
        var containerName = $"prr-agent-{run.Id}";
        var spec = AgentContainerCommand.Build(agent.CreateReviewProcess(request), container, checkout.RepositoryDirectory, containerName, hostEnvironment);

        // Wait for the agent without throwing, so the container is removed whether the review finished, failed or was
        // cut short; awaiting the run again afterwards returns its result or rethrows its own error.
        var agentRun = _processRunner.RunAsync(spec, run.LineObserver, token);
        await ((Task)agentRun).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Stopping the CLI does not always stop the container, so remove it by name. It is usually gone already.
        using (var cleanupCts = new CancellationTokenSource(ContainerCleanupTimeout))
        {
            _ = await _processRunner
                .RunAsync(AgentContainerCommand.BuildRemove(container, containerName, hostEnvironment), outputObserver: null, cleanupCts.Token)
                .ConfigureAwait(false);
        }

        var result = await agentRun.ConfigureAwait(false);
        return (result, Path.Combine(checkout.RootDirectory, ReviewOutputFileName));
    }

    /// <summary>Checks that the pull request is open and, for a collaborator, that the repository is public unless allowed.</summary>
    /// <param name="run">Review run.</param>
    /// <param name="settings">Settings snapshot.</param>
    /// <param name="gitEnv">Environment with the owner's GitHub token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the checks.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when a collaborator targets a private repository.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the pull request is not open or cannot be read.</exception>
    private async Task EnsureReviewableAsync(
        ReviewRun run,
        ReviewerSettings settings,
        IReadOnlyDictionary<string, string?> gitEnv,
        CancellationToken cancellationToken)
    {
        var target = run.Target;
        if (run.IsGuestRun && !settings.AllowGuestPrivateRepositories)
        {
            var visibility = await _processRunner
                .RunAsync(new("gh", ["api", $"repos/{target.RepoSlug}", "--jq", ".private"], Environment: gitEnv), outputObserver: null, cancellationToken)
                .ConfigureAwait(false);

            // Anything but an explicit "false" (an error, an unexpected answer) is treated as private.
            if (!visibility.Succeeded || !string.Equals(visibility.StandardOutput.Trim(), "false", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Collaborators can only request reviews of public repositories.");
            }
        }

        var number = target.PullNumber.ToString(CultureInfo.InvariantCulture);
        var state = await _processRunner
            .RunAsync(new("gh", ["pr", "view", number, "--repo", target.RepoSlug, "--json", "state", "--jq", ".state"], Environment: gitEnv), outputObserver: null, cancellationToken)
            .ConfigureAwait(false);
        if (!state.Succeeded)
        {
            throw new InvalidOperationException($"Could not find pull request {target.RepoSlug}#{number}.");
        }

        if (!string.Equals(state.StandardOutput.Trim(), "OPEN", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Pull request {target.RepoSlug}#{number} is not open.");
        }
    }

    /// <summary>Posts <paramref name="body"/> as a comment-only review pinned to the reviewed commit.</summary>
    /// <param name="run">Review run.</param>
    /// <param name="checkout">Checkout holding the reviewed commit.</param>
    /// <param name="body">Review body.</param>
    /// <param name="gitEnv">Environment with the owner's GitHub token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Link to the posted review, when GitHub returns one.</returns>
    /// <exception cref="InvalidOperationException">Thrown when GitHub rejects the review.</exception>
    private async Task<Uri?> PostReviewAsync(
        ReviewRun run,
        PullRequestCheckout checkout,
        string body,
        IReadOnlyDictionary<string, string?> gitEnv,
        CancellationToken cancellationToken)
    {
        var bodyPath = Path.Combine(checkout.RootDirectory, ReviewBodyFileName);
        await File.WriteAllTextAsync(bodyPath, body, cancellationToken).ConfigureAwait(false);

        // The event is always COMMENT: this tool never approves or requests changes. commit_id pins the review
        // to the commit the agent read, so a push made during the review cannot inherit it.
        var target = run.Target;
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"repos/{target.RepoSlug}/pulls/{target.PullNumber}/reviews");
        var result = await _processRunner
            .RunAsync(
                new("gh", ["api", "--method", "POST", endpoint, "-f", "event=COMMENT", "-f", $"commit_id={checkout.HeadSha}", "-F", $"body=@{bodyPath}", "--jq", ".html_url"], Environment: gitEnv),
                outputObserver: null,
                cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"GitHub rejected the review: {result.StandardError.Trim()}");
        }

        return WebUriParser.TryParse(result.StandardOutput.Trim(), out var url) && url.Scheme == Uri.UriSchemeHttps ? url : null;
    }

    /// <summary>Records a review event for <paramref name="requester"/>.</summary>
    /// <param name="action">Event name.</param>
    /// <param name="outcome">Outcome.</param>
    /// <param name="requester">Requester.</param>
    /// <param name="target">Affected pull request.</param>
    /// <param name="detail">Extra context.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Audit(string action, string outcome, ReviewRequester requester, string target, string? detail) =>
        _auditLog?.Record("review", action, outcome, requester.IsOwner ? "owner" : $"{requester.Id} ({requester.Label})", source: null, target, detail);

    /// <summary>Records a run lifecycle event.</summary>
    /// <param name="run">Run.</param>
    /// <param name="action">Event name.</param>
    /// <param name="outcome">Outcome.</param>
    /// <param name="detail">Extra context.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AuditRun(ReviewRun run, string action, string outcome, string? detail) =>
        _auditLog?.Record("review", action, outcome, run.IsGuestRun ? $"{run.RequesterId} ({run.TriggeredBy})" : "owner", source: null, run.Target.HtmlUrl, $"run {run.Id}: {detail}");

    /// <summary>Disposes and forgets the oldest finished runs beyond <see cref="MaxRetainedFinishedRuns"/>.</summary>
    private void PruneFinishedRuns()
    {
        var finished = new List<ReviewRun>();
        foreach (var (_, run) in _runsById)
        {
            if (!run.IsActive)
            {
                finished.Add(run);
            }
        }

        if (finished.Count <= MaxRetainedFinishedRuns)
        {
            return;
        }

        finished.Sort(static (a, b) => b.StartedAt.CompareTo(a.StartedAt));
        for (var i = MaxRetainedFinishedRuns; i < finished.Count; i++)
        {
            if (_runsById.TryRemove(finished[i].Id, out var removed))
            {
                removed.Dispose();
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

    /// <summary>Lets go of <see cref="_concurrencyGate"/>, disposing it when nothing else holds it.</summary>
    private void ReleaseGateHold()
    {
        if (Interlocked.Decrement(ref _gateHolders) == 0)
        {
            _concurrencyGate.Dispose();
        }
    }
}
