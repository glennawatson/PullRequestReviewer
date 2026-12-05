// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Dependencies;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Review;

/// <summary>
/// Orchestrates pull request review jobs with bounded local concurrency, scratch dependency checks,
/// mandatory review verification, optional owner approval gates, <c>gh</c> publishing, and <see cref="ReactiveUI.Primitives"/> streams.
/// </summary>
[DebuggerDisplay("ReviewCoordinator: ActiveOrRecent={_jobs.Count}")]
public sealed class ReviewCoordinator : IDisposable
{
    /// <summary>Default caller tag when enqueued by the local PC owner.</summary>
    private const string LocalOwnerActorValue = "local-owner";

    /// <summary>Maximum changed files fetched per pull request during dependency detection.</summary>
    private const int MaxChangedFilesInspected = 300;

    /// <summary>GitHub REST page size for pull request files.</summary>
    private const int FilesPageSize = 100;

    /// <summary>Hex suffix length appended to job identifiers.</summary>
    private const int JobIdRandomChars = 8;

    /// <summary>Reviewer configuration.</summary>
    private readonly ReviewerOptions _options;

    /// <summary>Refit GitHub REST client.</summary>
    private readonly IGitHubApi _gitHubApi;

    /// <summary>Scratch workspace manager.</summary>
    private readonly ScratchWorkspaceManager _scratchManager;

    /// <summary>Local CLI coding agent runner.</summary>
    private readonly IAgentReviewRunner _agentRunner;

    /// <summary>Host GitHub CLI service.</summary>
    private readonly GitHubCliService _gitHubCli;

    /// <summary>Security audit log.</summary>
    private readonly SecurityAuditLog _auditLog;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Limits concurrent local review executions.</summary>
    private readonly SemaphoreSlim _concurrencyGate;

    /// <summary>Active and completed job handles keyed by job identifier.</summary>
    private readonly ConcurrentDictionary<string, JobHandle> _jobs = new(StringComparer.Ordinal);

    /// <summary>Broadcasts summary transitions across all jobs.</summary>
    private readonly SerializedSignal<ReviewJobSummary> _jobUpdates = Signal.Serialized<ReviewJobSummary>();

    /// <summary>Broadcasts events across all jobs.</summary>
    private readonly SerializedSignal<ReviewJobEvent> _allEvents = Signal.Serialized<ReviewJobEvent>();

    /// <summary>Allowed GitHub source policy.</summary>
    private AllowedSourcePolicy _policy;

    /// <summary>Runtime toggle controlling whether verified reviews publish automatically or wait for owner approval.</summary>
    private bool _autoPublishEnabled;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewCoordinator"/> class.</summary>
    /// <param name="options">The reviewer configuration.</param>
    /// <param name="policy">The allowed GitHub source policy.</param>
    /// <param name="gitHubApi">The Refit GitHub REST client.</param>
    /// <param name="scratchManager">The scratch workspace manager.</param>
    /// <param name="agentRunner">The local CLI coding agent runner.</param>
    /// <param name="gitHubCli">The <c>gh</c> CLI service.</param>
    /// <param name="auditLog">The security audit log.</param>
    public ReviewCoordinator(
        ReviewerOptions options,
        AllowedSourcePolicy policy,
        IGitHubApi gitHubApi,
        ScratchWorkspaceManager scratchManager,
        IAgentReviewRunner agentRunner,
        GitHubCliService gitHubCli,
        SecurityAuditLog auditLog)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(gitHubApi);
        ArgumentNullException.ThrowIfNull(scratchManager);
        ArgumentNullException.ThrowIfNull(agentRunner);
        ArgumentNullException.ThrowIfNull(gitHubCli);
        ArgumentNullException.ThrowIfNull(auditLog);

        _options = options;
        _policy = policy;
        _gitHubApi = gitHubApi;
        _scratchManager = scratchManager;
        _agentRunner = agentRunner;
        _gitHubCli = gitHubCli;
        _auditLog = auditLog;
        _timeProvider = TimeProvider.System;
        _autoPublishEnabled = options.AutoPublishVerifiedReviews;

        var maxParallel = Math.Max(1, options.MaxConcurrentReviews);
        _concurrencyGate = new(maxParallel, maxParallel);
    }

    /// <summary>Initializes a new instance of the <see cref="ReviewCoordinator"/> class with an explicit clock provider.</summary>
    /// <param name="options">The reviewer configuration.</param>
    /// <param name="gitHubApi">The Refit GitHub REST client.</param>
    /// <param name="scratchManager">The scratch workspace manager.</param>
    /// <param name="agentRunner">The local CLI coding agent runner.</param>
    /// <param name="gitHubCli">The <c>gh</c> CLI service.</param>
    /// <param name="auditLog">The security audit log.</param>
    /// <param name="timeProvider">The clock provider.</param>
    public ReviewCoordinator(
        ReviewerOptions options,
        IGitHubApi gitHubApi,
        ScratchWorkspaceManager scratchManager,
        IAgentReviewRunner agentRunner,
        GitHubCliService gitHubCli,
        SecurityAuditLog auditLog,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(gitHubApi);
        ArgumentNullException.ThrowIfNull(scratchManager);
        ArgumentNullException.ThrowIfNull(agentRunner);
        ArgumentNullException.ThrowIfNull(gitHubCli);
        ArgumentNullException.ThrowIfNull(auditLog);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options;
        _policy = new(options);
        _gitHubApi = gitHubApi;
        _scratchManager = scratchManager;
        _agentRunner = agentRunner;
        _gitHubCli = gitHubCli;
        _auditLog = auditLog;
        _timeProvider = timeProvider;
        _autoPublishEnabled = options.AutoPublishVerifiedReviews;

        var maxParallel = Math.Max(1, options.MaxConcurrentReviews);
        _concurrencyGate = new(maxParallel, maxParallel);
    }

    /// <summary>Gets the default caller tag when enqueued by the local PC owner.</summary>
    public static string LocalOwnerActor => LocalOwnerActorValue;

    /// <summary>Gets a live stream of summary transitions across all jobs.</summary>
    public IObservable<ReviewJobSummary> JobUpdates => _jobUpdates;

    /// <summary>Gets a live stream of log and stage events across all jobs.</summary>
    public IObservable<ReviewJobEvent> AllEvents => _allEvents;

    /// <summary>Gets or sets a value indicating whether verified reviews publish automatically to GitHub.</summary>
    public bool AutoPublishVerifiedReviews
    {
        get => Volatile.Read(ref _autoPublishEnabled);
        set => Volatile.Write(ref _autoPublishEnabled, value);
    }

    /// <summary>Updates the active allow-list policy when changed in Admin Mode.</summary>
    /// <param name="policy">The updated allow-list policy.</param>
    public void UpdatePolicy(AllowedSourcePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        Volatile.Write(ref _policy, policy);
    }

    /// <summary>Enqueues a review job attributed to the local PC owner.</summary>
    /// <param name="request">The review request specifying owner, repository and pull request number.</param>
    /// <returns>The initial queued job summary.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReviewJobSummary Enqueue(TriggerReviewRequest request) =>
        Enqueue(request, LocalOwnerActorValue);

    /// <summary>Validates the target repository against the allow-list and enqueues a new review job.</summary>
    /// <param name="request">The review request specifying owner, repository and pull request number.</param>
    /// <param name="triggeredBy">Identifies the caller session (<c>local-owner</c> or invite label).</param>
    /// <returns>The initial queued job summary.</returns>
    /// <exception cref="InvalidOperationException">Thrown if a duplicate job ID collision occurs.</exception>
    public ReviewJobSummary Enqueue(TriggerReviewRequest request, string triggeredBy)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.PullNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);

        Volatile.Read(ref _policy).EnsureRepositoryAllowed(request.Owner, request.Repository);

        var now = _timeProvider.GetUtcNow();
        var jobId = CreateJobId(request.Owner, request.Repository, request.PullNumber, now);
        var initial = CreateInitialSummary(jobId, request, now, triggeredBy);

        var handle = CreateAndRegisterJobHandle(jobId, initial);
        PublishSummary(handle, initial);
        PublishEvent(handle, ReviewStage.Queued, $"Queued review for {request.Owner}/{request.Repository}#{request.PullNumber} (by {triggeredBy}).");
        _auditLog.Record(triggeredBy, "review", $"Triggered PR review {request.Owner}/{request.Repository}#{request.PullNumber} (job {jobId}).");

        StartBackgroundExecution(handle, request);
        return initial;
    }

    /// <summary>Approves and publishes a job currently held in <see cref="ReviewStage.AwaitingApproval"/>.</summary>
    /// <param name="jobId">The review job identifier.</param>
    /// <param name="cancellationToken">Cancels the <c>gh pr review</c> command.</param>
    /// <returns>The completed or failed job summary.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="jobId"/> does not exist.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the job is not awaiting approval.</exception>
    public async Task<ReviewJobSummary> ApproveAndPublishAsync(string jobId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        if (!_jobs.TryGetValue(jobId, out var handle))
        {
            throw new KeyNotFoundException($"Unknown review job '{jobId}'.");
        }

        var snapshot = handle.SummarySignal.Value;
        if (snapshot.Stage != ReviewStage.AwaitingApproval || string.IsNullOrWhiteSpace(snapshot.VerifiedMarkdown))
        {
            throw new InvalidOperationException($"Job '{jobId}' is in stage '{snapshot.Stage}' and is not awaiting approval.");
        }

        var tempWorkspace = _scratchManager.PrepareTemporaryPublishDirectory(jobId);
        try
        {
            return await PublishVerifiedJobAsync(
                handle,
                tempWorkspace,
                snapshot.VerifiedMarkdown,
                snapshot.Verdict ?? ReviewVerdict.Comment,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _scratchManager.CleanupWorkspace(tempWorkspace);
        }
    }

    /// <summary>Lists recent and active review jobs ordered newest first.</summary>
    /// <returns>The job summaries.</returns>
    public IReadOnlyList<ReviewJobSummary> ListJobs()
    {
        var list = new List<ReviewJobSummary>(_jobs.Count);
        foreach (var pair in _jobs)
        {
            if (pair.Value.SummarySignal.TryGetValue(out var summary) && summary is not null)
            {
                list.Add(summary);
            }
        }

        list.Sort(static (left, right) => right.CreatedAt.CompareTo(left.CreatedAt));
        return list;
    }

    /// <summary>Tries to read the current summary for <paramref name="jobId"/>.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="summary">The current job summary when found.</param>
    /// <returns><see langword="true"/> when the job exists; otherwise, <see langword="false"/>.</returns>
    public bool TryGetJob(string jobId, [NotNullWhen(true)] out ReviewJobSummary? summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (_jobs.TryGetValue(jobId, out var handle) && handle.SummarySignal.TryGetValue(out summary) && summary is not null)
        {
            return true;
        }

        summary = null;
        return false;
    }

    /// <summary>Tries to subscribe to the replayed and live event stream for <paramref name="jobId"/>.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="events">The replay signal carrying all past and future events for the job.</param>
    /// <returns><see langword="true"/> when the job exists; otherwise, <see langword="false"/>.</returns>
    public bool TryGetJobEvents(string jobId, [NotNullWhen(true)] out IObservable<ReviewJobEvent>? events)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (_jobs.TryGetValue(jobId, out var handle))
        {
            events = handle.EventsSignal;
            return true;
        }

        events = null;
        return false;
    }

    /// <summary>Reads a cursor-indexed event slice for HTTP polling over tunnels that buffer SSE.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="afterIndex">Zero-based event cursor.</param>
    /// <param name="slice">The resulting summary and delta events.</param>
    /// <returns><see langword="true"/> when the job exists; otherwise, <see langword="false"/>.</returns>
    public bool TryGetEventFeedSlice(string jobId, int afterIndex, [NotNullWhen(true)] out ReviewEventFeedSlice? slice)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (!_jobs.TryGetValue(jobId, out var handle))
        {
            slice = null;
            return false;
        }

        var events = handle.ReadEventsFrom(Math.Max(0, afterIndex), out var nextIndex);
        slice = new(handle.SummarySignal.Value, events, nextIndex);
        return true;
    }

    /// <summary>Awaits completion (or <see cref="ReviewStage.AwaitingApproval"/>) of <paramref name="jobId"/>.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationToken">Cancels waiting for the job (without cancelling the job itself).</param>
    /// <returns>The resulting job summary.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="jobId"/> does not exist.</exception>
    public async Task<ReviewJobSummary> WaitForCompletionAsync(string jobId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (!_jobs.TryGetValue(jobId, out var handle))
        {
            throw new KeyNotFoundException($"Unknown review job '{jobId}'.");
        }

        await handle.ExecutionTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        return handle.SummarySignal.Value;
    }

    /// <summary>Requests cancellation of an in-flight review job.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns><see langword="true"/> when the job was found and signalled; otherwise, <see langword="false"/>.</returns>
    public bool CancelJob(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (!_jobs.TryGetValue(jobId, out var handle))
        {
            return false;
        }

        handle.Cancellation.Cancel();
        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var pair in _jobs)
        {
            pair.Value.Cancellation.Cancel();
            pair.Value.Dispose();
        }

        _jobUpdates.Dispose();
        _allEvents.Dispose();
        _concurrencyGate.Dispose();
    }

    /// <summary>Creates the initial <see cref="ReviewJobSummary"/> for an enqueued request.</summary>
    /// <param name="jobId">Input job id value.</param>
    /// <param name="request">Input request value.</param>
    /// <param name="now">Input now value.</param>
    /// <param name="triggeredBy">Input triggered by value.</param>
    /// <returns>Computed result value.</returns>
    private static ReviewJobSummary CreateInitialSummary(
        string jobId,
        TriggerReviewRequest request,
        DateTimeOffset now,
        string triggeredBy) =>
        new(
            JobId: jobId,
            Owner: request.Owner,
            Repository: request.Repository,
            PullNumber: request.PullNumber,
            PullRequestTitle: null,
            PullRequestUrl: string.Create(CultureInfo.InvariantCulture, $"https://github.com/{request.Owner}/{request.Repository}/pull/{request.PullNumber}"),
            HeadBranch: null,
            BaseBranch: null,
            HeadSha: null,
            Stage: ReviewStage.Queued,
            IsDependencyUpdate: request.ForceDependencyCheck,
            DependencyReason: null,
            DetectedDependencies: [],
            ScratchFilesCount: 0,
            Verdict: null,
            VerificationPassed: false,
            PublishedReviewUrl: null,
            VerifiedMarkdown: null,
            ErrorMessage: null,
            CreatedAt: now,
            CompletedAt: null,
            TriggeredBy: triggeredBy);

    /// <summary>Formats a unique timestamped job identifier.</summary>
    /// <param name="owner">Input owner value.</param>
    /// <param name="repo">Input repo value.</param>
    /// <param name="pullNumber">Input pull number value.</param>
    /// <param name="now">Input now value.</param>
    /// <returns>Computed result value.</returns>
    private static string CreateJobId(string owner, string repo, int pullNumber, DateTimeOffset now)
    {
        var stamp = now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var suffix = Guid.NewGuid().ToString("N")[..JobIdRandomChars];
        return string.Create(CultureInfo.InvariantCulture, $"{owner}-{repo}-pr{pullNumber}-{stamp}-{suffix}");
    }

    /// <summary>Executes all stages of a queued review job.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="request">Input request value.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task ExecuteJobAsync(JobHandle handle, TriggerReviewRequest request)
    {
        var ct = handle.Cancellation.Token;
        PreparedScratchWorkspace? workspace = null;
        var enteredGate = false;

        try
        {
            await _concurrencyGate.WaitAsync(ct).ConfigureAwait(false);
            enteredGate = true;

            workspace = await ValidateAndPrepareScratchAsync(handle, request, ct).ConfigureAwait(false);
            await RunDraftVerifyAndPublishAsync(handle, request, workspace, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CancelJobHandle(handle);
        }
        catch (Exception ex)
        {
            var count = workspace is null ? 0 : _scratchManager.CountDownloadedScratchFiles(workspace);
            FailJob(handle, ex.Message, count);
        }
        finally
        {
            CleanupJobResources(workspace, enteredGate);
        }
    }

    /// <summary>Fetches pull request metadata and prepares the local scratch workspace.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="request">Input request value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<PreparedScratchWorkspace> ValidateAndPrepareScratchAsync(
        JobHandle handle,
        TriggerReviewRequest request,
        CancellationToken cancellationToken)
    {
        TransitionStage(handle, ReviewStage.Validating, $"Fetching {request.Owner}/{request.Repository}#{request.PullNumber} metadata via Refit...");
        var pullRequest = await _gitHubApi
            .GetPullRequestAsync(request.Owner, request.Repository, request.PullNumber, cancellationToken)
            .ConfigureAwait(false);

        var files = await CollectChangedFilesAsync(request.Owner, request.Repository, request.PullNumber, cancellationToken).ConfigureAwait(false);
        var detection = DependencyChangeDetector.Analyze(pullRequest, files);
        var requireDepCheck = detection.IsDependencyUpdate || request.ForceDependencyCheck;

        PublishSummary(handle, handle.SummarySignal.Value with
        {
            PullRequestTitle = pullRequest.Title,
            PullRequestUrl = string.IsNullOrWhiteSpace(pullRequest.HtmlUrl) ? handle.SummarySignal.Value.PullRequestUrl : pullRequest.HtmlUrl,
            HeadBranch = pullRequest.Head.Ref,
            BaseBranch = pullRequest.Base.Ref,
            HeadSha = pullRequest.Head.Sha,
            IsDependencyUpdate = requireDepCheck,
            DependencyReason = detection.DetectionReason,
            DetectedDependencies = detection.Changes,
            Stage = ReviewStage.PreparingScratch,
        });
        PublishEvent(handle, ReviewStage.PreparingScratch, $"Loaded '{pullRequest.Title}' ({files.Count} file(s)). {detection.DetectionReason}");

        var workspace = await _scratchManager
            .PrepareAsync(handle.SummarySignal.Value.JobId, request.Owner, request.Repository, pullRequest, detection, cancellationToken)
            .ConfigureAwait(false);
        PublishEvent(handle, ReviewStage.PreparingScratch, $"Prepared isolated scratch workspace '{workspace.WorkspacePath}'.");
        return workspace;
    }

    /// <summary>Streams up to <see cref="MaxChangedFilesInspected"/> modified files for dependency analysis.</summary>
    /// <param name="owner">Input owner value.</param>
    /// <param name="repo">Input repo value.</param>
    /// <param name="pullNumber">Input pull number value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<List<GitHubPullRequestFile>> CollectChangedFilesAsync(
        string owner,
        string repo,
        int pullNumber,
        CancellationToken cancellationToken)
    {
        var files = new List<GitHubPullRequestFile>();
        var sequence = _gitHubApi.ListPullRequestFiles(owner, repo, pullNumber, FilesPageSize);
        await foreach (var file in sequence.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            files.Add(file);
            if (files.Count >= MaxChangedFilesInspected)
            {
                break;
            }
        }

        return files;
    }

    /// <summary>Executes drafting, mandatory verification, and automatic or held publication.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="request">Input request value.</param>
    /// <param name="workspace">Input workspace value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task RunDraftVerifyAndPublishAsync(
        JobHandle handle,
        TriggerReviewRequest request,
        PreparedScratchWorkspace workspace,
        CancellationToken cancellationToken)
    {
        var requireDepCheck = handle.SummarySignal.Value.IsDependencyUpdate;
        var context = new AgentReviewContext(request.Owner, request.Repository, request.PullNumber, workspace, requireDepCheck);

        TransitionStage(handle, ReviewStage.DraftingReview, "Starting sandboxed CLI coding agent with gh credentials...");
        var draft = await _agentRunner
            .DraftReviewAsync(context, line => PublishEvent(handle, ReviewStage.DraftingReview, line), cancellationToken)
            .ConfigureAwait(false);

        TransitionStage(handle, ReviewStage.VerifyingReview, "Checking drafted review against gh pr diff and scratch artifacts...");
        var verification = await _agentRunner
            .VerifyReviewAsync(context, draft, line => PublishEvent(handle, ReviewStage.VerifyingReview, line), cancellationToken)
            .ConfigureAwait(false);

        if (!verification.Passed)
        {
            FailJob(handle, verification.FailureReason ?? "Review verification check failed.", verification.ScratchFilesCount);
            return;
        }

        PublishSummary(handle, handle.SummarySignal.Value with
        {
            ScratchFilesCount = verification.ScratchFilesCount,
            Verdict = verification.FinalVerdict,
            VerificationPassed = true,
            VerifiedMarkdown = verification.VerifiedMarkdown,
        });

        if (!AutoPublishVerifiedReviews)
        {
            TransitionStage(handle, ReviewStage.AwaitingApproval, "Review verified and awaiting local owner approval before posting to GitHub.");
            return;
        }

        _ = await PublishVerifiedJobAsync(
            handle,
            workspace.WorkspacePath,
            verification.VerifiedMarkdown,
            verification.FinalVerdict,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Publishes the verified review via <c>gh pr review</c> and marks the job complete.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="workspacePath">Input workspace path value.</param>
    /// <param name="verifiedMarkdown">Input verified markdown value.</param>
    /// <param name="verdict">Input verdict value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<ReviewJobSummary> PublishVerifiedJobAsync(
        JobHandle handle,
        string workspacePath,
        string verifiedMarkdown,
        ReviewVerdict verdict,
        CancellationToken cancellationToken)
    {
        var current = handle.SummarySignal.Value;
        TransitionStage(handle, ReviewStage.PublishingReview, $"Submitting verified review ({verdict}) via gh pr review...");

        var publishedUrl = await _gitHubCli.PublishAndConfirmReviewAsync(
            new(current.Owner, current.Repository, current.PullNumber, workspacePath, verifiedMarkdown, verdict),
            line => PublishEvent(handle, ReviewStage.PublishingReview, line),
            cancellationToken).ConfigureAwait(false);

        var completed = handle.SummarySignal.Value with
        {
            Stage = ReviewStage.Completed,
            PublishedReviewUrl = publishedUrl,
            CompletedAt = _timeProvider.GetUtcNow(),
        };
        PublishSummary(handle, completed);
        PublishEvent(handle, ReviewStage.Completed, $"Published and confirmed review on GitHub: {publishedUrl}");
        handle.EventsSignal.OnCompleted();

        _auditLog.Record(current.TriggeredBy, "review", $"Published verified review ({verdict}) to {publishedUrl}.");
        return completed;
    }

    /// <summary>Cleans up temporary scratch workspaces and releases the concurrency semaphore.</summary>
    /// <param name="workspace">Input workspace value.</param>
    /// <param name="enteredGate"><see langword="true"/> to enable entered gate; otherwise, <see langword="false"/>.</param>
    private void CleanupJobResources(PreparedScratchWorkspace? workspace, bool enteredGate)
    {
        if (workspace is not null && _options.DeleteScratchOnCompletion)
        {
            try
            {
                _scratchManager.CleanupWorkspace(workspace.WorkspacePath);
            }
            catch (IOException)
            {
                // Best-effort cleanup of temporary scratch directory.
            }
        }

        if (enteredGate)
        {
            try
            {
                _ = _concurrencyGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Coordinator disposed while job was unwinding.
            }
        }
    }

    /// <summary>Transitions <paramref name="handle"/> to <see cref="ReviewStage.Canceled"/>.</summary>
    /// <param name="handle">Input handle value.</param>
    private void CancelJobHandle(JobHandle handle)
    {
        var canceled = handle.SummarySignal.Value with
        {
            Stage = ReviewStage.Canceled,
            ErrorMessage = "Review job was cancelled.",
            CompletedAt = _timeProvider.GetUtcNow(),
        };
        PublishSummary(handle, canceled);
        PublishEvent(handle, ReviewStage.Canceled, "Review job was cancelled.", isError: true);
        handle.EventsSignal.OnCompleted();
    }

    /// <summary>Transitions <paramref name="handle"/> to a new stage and emits a progress message.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="stage">Input stage value.</param>
    /// <param name="message">Input message value.</param>
    private void TransitionStage(JobHandle handle, ReviewStage stage, string message)
    {
        PublishSummary(handle, handle.SummarySignal.Value with { Stage = stage });
        PublishEvent(handle, stage, message);
    }

    /// <summary>Transitions <paramref name="handle"/> to <see cref="ReviewStage.Failed"/>.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="errorMessage">Input error message value.</param>
    /// <param name="scratchFilesCount">Input scratch files count value.</param>
    private void FailJob(JobHandle handle, string errorMessage, int scratchFilesCount)
    {
        var failed = handle.SummarySignal.Value with
        {
            Stage = ReviewStage.Failed,
            ScratchFilesCount = scratchFilesCount,
            ErrorMessage = errorMessage,
            CompletedAt = _timeProvider.GetUtcNow(),
        };
        PublishSummary(handle, failed);
        PublishEvent(handle, ReviewStage.Failed, errorMessage, isError: true);
        handle.EventsSignal.OnCompleted();
    }

    /// <summary>Emits an updated <see cref="ReviewJobSummary"/> to per-job and global subscribers.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="summary">Input summary value.</param>
    private void PublishSummary(JobHandle handle, ReviewJobSummary summary)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        handle.SummarySignal.OnNext(summary);
        _jobUpdates.OnNext(summary);
    }

    /// <summary>Emits a sequenced <see cref="ReviewJobEvent"/> to per-job and global subscribers.</summary>
    /// <param name="handle">Input handle value.</param>
    /// <param name="stage">Input stage value.</param>
    /// <param name="message">Input message value.</param>
    /// <param name="isError"><see langword="true"/> to enable is error; otherwise, <see langword="false"/>.</param>
    private void PublishEvent(JobHandle handle, ReviewStage stage, string message, bool isError = false)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var evt = handle.AppendEvent(_timeProvider.GetUtcNow(), stage, message, isError);
        _allEvents.OnNext(evt);
    }

    /// <summary>Creates and registers a new <see cref="JobHandle"/> in <see cref="_jobs"/>.</summary>
    /// <param name="jobId">Unique job identifier.</param>
    /// <param name="initial">Initial job summary.</param>
    /// <returns>Registered job handle.</returns>
    /// <exception cref="InvalidOperationException">Thrown if <paramref name="jobId"/> is already registered.</exception>
    private JobHandle CreateAndRegisterJobHandle(string jobId, ReviewJobSummary initial)
    {
        var handle = new JobHandle(initial);
        if (!_jobs.TryAdd(jobId, handle))
        {
            handle.Dispose();
            throw new InvalidOperationException($"Duplicate review job identifier '{jobId}'.");
        }

        return handle;
    }

    /// <summary>Starts the background execution pipeline for a registered <see cref="JobHandle"/>.</summary>
    /// <param name="handle">Registered job handle.</param>
    /// <param name="request">Trigger request.</param>
    private void StartBackgroundExecution(JobHandle handle, TriggerReviewRequest request) =>
        handle.ExecutionTask = ExecuteJobAsync(handle, request);

    /// <summary>Holds reactive state and indexed event history for one review job.</summary>
    /// <param name="initial">Initial queued job summary.</param>
    private sealed class JobHandle(ReviewJobSummary initial) : IDisposable
    {
        /// <summary>Replay buffer capacity per job event signal.</summary>
        private const int JobReplayBufferSize = 512;

        /// <summary>Synchronizes indexed event list access.</summary>
        private readonly Lock _eventLock = new();

        /// <summary>Sequential event log used for cursor polling.</summary>
        private readonly List<ReviewJobEvent> _eventList = [];

        /// <summary>Gets the latest summary signal.</summary>
        public BehaviorSignal<ReviewJobSummary> SummarySignal { get; } = new(initial);

        /// <summary>Gets the bounded replay signal for streaming subscribers.</summary>
        public ReplaySignal<ReviewJobEvent> EventsSignal { get; } = new(JobReplayBufferSize, TimeSpan.MaxValue);

        /// <summary>Gets the per-job cancellation source.</summary>
        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>Gets or sets the background execution task.</summary>
        public Task ExecutionTask { get; set; } = Task.CompletedTask;

        /// <summary>Appends a sequenced event and pushes it to <see cref="EventsSignal"/>.</summary>
        /// <param name="timestamp">Input timestamp value.</param>
        /// <param name="stage">Input stage value.</param>
        /// <param name="message">Input message value.</param>
        /// <param name="isError"><see langword="true"/> to enable is error; otherwise, <see langword="false"/>.</param>
        /// <returns>Computed result value.</returns>
        public ReviewJobEvent AppendEvent(DateTimeOffset timestamp, ReviewStage stage, string message, bool isError)
        {
            ReviewJobEvent created;
            lock (_eventLock)
            {
                created = new(SummarySignal.Value.JobId, _eventList.Count, timestamp, stage, message, isError);
                _eventList.Add(created);
            }

            EventsSignal.OnNext(created);
            return created;
        }

        /// <summary>Reads events starting at <paramref name="startIndex"/> for HTTP polling.</summary>
        /// <param name="startIndex">Input start index value.</param>
        /// <param name="nextIndex">Input next index value.</param>
        /// <returns>Computed result value.</returns>
        public ReviewJobEvent[] ReadEventsFrom(int startIndex, out int nextIndex)
        {
            lock (_eventLock)
            {
                nextIndex = _eventList.Count;
                if (startIndex >= _eventList.Count)
                {
                    return [];
                }

                var count = _eventList.Count - startIndex;
                var slice = new ReviewJobEvent[count];
                _eventList.CopyTo(startIndex, slice, 0, count);
                return slice;
            }
        }

        /// <summary>Disposes signals and cancellation resources.</summary>
        public void Dispose()
        {
            Cancellation.Dispose();
            SummarySignal.Dispose();
            EventsSignal.Dispose();
        }
    }
}
