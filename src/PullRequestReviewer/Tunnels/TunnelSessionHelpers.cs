// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary>Shared static helpers for launching CLI tunnel processes and awaiting announced HTTPS URLs.</summary>
public static class TunnelSessionHelpers
{
    /// <summary>Maximum seconds to wait for a CLI tunnel to announce its public HTTPS URL before returning with any fallback URI.</summary>
    private const int UrlAnnouncementTimeoutSeconds = 12;

    /// <summary>Replay capacity for tunnel log lines.</summary>
    private const int LogReplayCapacity = 256;

    /// <summary>Polling interval in milliseconds while waiting for an announced URL.</summary>
    private const int PollIntervalMilliseconds = 150;

    /// <summary>Starts <paramref name="spec"/> via <paramref name="runner"/> and waits up to the announcement window for an HTTPS URL.</summary>
    /// <param name="kind">Tunnel kind.</param>
    /// <param name="runner">Process runner.</param>
    /// <param name="spec">Tunnel CLI invocation.</param>
    /// <param name="knownPublicUri">Optional pre-known public URI (such as a static ngrok domain or Named Tunnel URL).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active <see cref="ITunnelSession"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<ITunnelSession> StartCliTunnelAsync(
        TunnelKind kind,
        IProcessRunner runner,
        ProcessSpec spec,
        Uri? knownPublicUri,
        CancellationToken cancellationToken) =>
        StartCliTunnelAsync(kind, runner, spec, knownPublicUri, TimeSpan.FromSeconds(UrlAnnouncementTimeoutSeconds), cancellationToken);

    /// <summary>Parses an optional HTTPS URL string when valid.</summary>
    /// <param name="rawUrl">Configured URL text.</param>
    /// <returns>Parsed <see cref="Uri"/> or <see langword="null"/>.</returns>
    public static Uri? TryParseConfiguredUri(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var trimmed = rawUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = $"https://{trimmed}";
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>Starts <paramref name="spec"/> via <paramref name="runner"/> and waits up to <paramref name="announcementTimeout"/> for an HTTPS URL.</summary>
    /// <param name="kind">Tunnel kind.</param>
    /// <param name="runner">Process runner.</param>
    /// <param name="spec">Tunnel CLI invocation.</param>
    /// <param name="knownPublicUri">Optional pre-known public URI (such as a static ngrok domain or Named Tunnel URL).</param>
    /// <param name="announcementTimeout">How long to wait for the CLI to print its address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active <see cref="ITunnelSession"/>.</returns>
    internal static async Task<ITunnelSession> StartCliTunnelAsync(
        TunnelKind kind,
        IProcessRunner runner,
        ProcessSpec spec,
        Uri? knownPublicUri,
        TimeSpan announcementTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(spec);

        var logs = new ReplaySignal<string>(LogReplayCapacity, TimeSpan.MaxValue);
        var urlTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var detectorSub = logs.Subscribe(line =>
        {
            if (CliProcessHelpers.TryExtractHttpsUri(line) is { } discovered)
            {
                _ = urlTcs.TrySetResult(discovered);
            }
        });

        var process = await runner.StartAsync(spec, logs, cancellationToken).ConfigureAwait(false);
        ITunnelSession? session = null;
        try
        {
            var resolvedUri = knownPublicUri ?? await WaitForAnnouncedUriAsync(process, urlTcs.Task, announcementTimeout, cancellationToken).ConfigureAwait(false);
            session = new ProcessTunnelSession(kind, process, resolvedUri, logs);
            return session;
        }
        finally
        {
            // A failed start must not leave the tunnel CLI running.
            if (session is null)
            {
                await process.DisposeAsync().ConfigureAwait(false);
                logs.Dispose();
            }
        }
    }

    /// <summary>Waits briefly for the CLI output stream to print an HTTPS URL while checking for early process exit.</summary>
    /// <param name="process">Started tunnel process.</param>
    /// <param name="urlTask">Task completing when a URL is spotted; it only ever succeeds.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="cancellationToken">Caller cancellation token.</param>
    /// <returns>Discovered <see cref="Uri"/> or <see langword="null"/> on timeout.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the tunnel CLI exits immediately during startup.</exception>
    private static async Task<Uri?> WaitForAnnouncedUriAsync(
        IRunningProcess process,
        Task<Uri> urlTask,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        using var pollTimer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollIntervalMilliseconds));
        try
        {
            while (!urlTask.IsCompleted)
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException("Tunnel client exited before establishing a public endpoint.");
                }

                _ = await pollTimer.WaitForNextTickAsync(timeoutCts.Token).ConfigureAwait(false);
            }

            return await urlTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // No address was printed in time; the tunnel keeps running and the owner can still share a configured URL.
            return null;
        }
    }

    /// <summary>Wraps an <see cref="IRunningProcess"/> and its reactive signals as an <see cref="ITunnelSession"/>.</summary>
    private sealed class ProcessTunnelSession : ITunnelSession
    {
        /// <summary>Underlying CLI process.</summary>
        private readonly IRunningProcess _process;

        /// <summary>Replay log stream.</summary>
        private readonly ReplaySignal<string> _logs;

        /// <summary>Active flag stream.</summary>
        private readonly BehaviorSignal<bool> _isActive = new(true);

        /// <summary>Atomic disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="ProcessTunnelSession"/> class.</summary>
        /// <param name="kind">Tunnel kind.</param>
        /// <param name="process">Running process.</param>
        /// <param name="publicUri">Resolved public URI.</param>
        /// <param name="logs">Replay log signal.</param>
        public ProcessTunnelSession(
            TunnelKind kind,
            IRunningProcess process,
            Uri? publicUri,
            ReplaySignal<string> logs)
        {
            Kind = kind;
            _process = process;
            PublicUri = publicUri;
            _logs = logs;
        }

        /// <inheritdoc />
        public TunnelKind Kind { get; }

        /// <inheritdoc />
        public Uri? PublicUri { get; }

        /// <inheritdoc />
        public IObservable<bool> IsActive => _isActive;

        /// <inheritdoc />
        public IObservable<string> Logs => _logs;

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _isActive.OnNext(false);
            _logs.OnCompleted();
            await _process.DisposeAsync().ConfigureAwait(false);
            _isActive.Dispose();
            _logs.Dispose();
        }
    }
}
