// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Agents;

/// <summary>Represents a live or completed pull request review run backed by <see cref="ReactiveUI.Primitives"/> observables.</summary>
[DebuggerDisplay("ReviewRun: {Id} ({Status})")]
public sealed class ReviewRun : IDisposable
{
    /// <summary>Maximum lines retained in the replay buffer for late UI subscribers.</summary>
    private const int ReplayBufferCapacity = 1024;

    /// <summary>Status signal.</summary>
    private readonly BehaviorSignal<ReviewRunStatus> _status = new(ReviewRunStatus.Queued);

    /// <summary>Replayed output line signal.</summary>
    private readonly ReplaySignal<string> _outputLines = new(ReplayBufferCapacity, TimeSpan.MaxValue);

    /// <summary>Cancellation source for stopping an in-flight run.</summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewRun"/> class.</summary>
    /// <param name="id">Unique run identifier.</param>
    /// <param name="target">Target pull request.</param>
    /// <param name="agentKind">Selected coding agent.</param>
    /// <param name="requester">Who asked for the review.</param>
    /// <param name="startedAt">UTC timestamp when queued.</param>
    public ReviewRun(
        string id,
        PullRequestTarget target,
        AgentKind agentKind,
        ReviewRequester requester,
        DateTimeOffset startedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(requester);

        Id = id;
        Target = target;
        AgentKind = agentKind;
        TriggeredBy = requester.Label;
        RequesterId = requester.Id;
        IsGuestRun = !requester.IsOwner;
        StartedAt = startedAt;
    }

    /// <summary>Gets the identity of the requester, used for limits and to decide who may see the run.</summary>
    public string RequesterId { get; }

    /// <summary>Gets a value indicating whether an invited collaborator started the run.</summary>
    public bool IsGuestRun { get; }

    /// <summary>Gets the link to the posted GitHub review once the run completes.</summary>
    public Uri? ReviewUrl { get; private set; }

    /// <summary>Gets a value indicating whether the run is queued or running.</summary>
    public bool IsActive => Status is ReviewRunStatus.Queued or ReviewRunStatus.Running;

    /// <summary>Gets the unique run identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the pull request being reviewed.</summary>
    public PullRequestTarget Target { get; }

    /// <summary>Gets the coding agent used for this run.</summary>
    public AgentKind AgentKind { get; }

    /// <summary>Gets the caller label that triggered the run.</summary>
    public string TriggeredBy { get; }

    /// <summary>Gets the UTC timestamp when the run was queued.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>Gets the UTC timestamp when the run finished, if completed.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Gets the failure message when <see cref="Status"/> is <see cref="ReviewRunStatus.Failed"/>.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>Gets the current status snapshot; a disposed run was cancelled, so it reports <see cref="ReviewRunStatus.Canceled"/>.</summary>
    public ReviewRunStatus Status => Volatile.Read(ref _disposed) == 0 ? _status.Value : ReviewRunStatus.Canceled;

    /// <summary>Gets an observable stream emitting the current status and every transition.</summary>
    public IObservable<ReviewRunStatus> StatusChanged => _status;

    /// <summary>Gets a replayed observable stream of stdout and stderr lines emitted during checkout and review.</summary>
    public IObservable<string> OutputLines => _outputLines;

    /// <summary>Gets a task that completes when the review run finishes.</summary>
    public Task Completion { get; internal set; } = Task.CompletedTask;

    /// <summary>Gets the cancellation token governing this run.</summary>
    internal CancellationToken CancellationToken => _cts.Token;

    /// <summary>Gets the line observer receiving live process output.</summary>
    internal IObserver<string> LineObserver => _outputLines;

    /// <summary>Requests cancellation of this review run. Does nothing once the run has been disposed.</summary>
    public void Cancel()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _cts.Cancel();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        _cts.Dispose();
        _outputLines.Dispose();
        _status.Dispose();
    }

    /// <summary>Appends a formatted status line to <see cref="OutputLines"/>.</summary>
    /// <param name="line">Message line.</param>
    internal void AppendLine(string line)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _outputLines.OnNext(line);
        }
    }

    /// <summary>Transitions the run to <see cref="ReviewRunStatus.Running"/>.</summary>
    internal void MarkRunning()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _status.OnNext(ReviewRunStatus.Running);
        }
    }

    /// <summary>Transitions the run to a terminal status and completes the line stream.</summary>
    /// <param name="finalStatus">Terminal status.</param>
    /// <param name="completedAt">Completion timestamp.</param>
    /// <param name="error">Optional error message.</param>
    internal void MarkFinished(ReviewRunStatus finalStatus, DateTimeOffset completedAt, string? error = null)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ErrorMessage = error;
        CompletedAt = completedAt;
        _status.OnNext(finalStatus);
        _outputLines.OnCompleted();
    }

    /// <summary>Records the link to the review posted on GitHub.</summary>
    /// <param name="reviewUrl">Posted review URL.</param>
    internal void SetReviewUrl(Uri reviewUrl) => ReviewUrl = reviewUrl;
}
