// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Execution;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Security;

/// <summary>Wraps a long-running tunnel child process and publishes discovered HTTPS URLs via <see cref="BehaviorSignal{T}"/>.</summary>
internal sealed class ProcessTunnelSession : IRemoteAccessSession
{
    /// <summary>Underlying tunnel child process.</summary>
    private readonly IRunningProcess _process;

    /// <summary>Optional post-stop cleanup delegate (such as <c>tailscale serve reset</c>).</summary>
    private readonly Func<CancellationToken, Task>? _afterStop;

    /// <summary>Replays the discovered public URL to subscribers.</summary>
    private readonly BehaviorSignal<string?> _publicUrls;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ProcessTunnelSession"/> class.</summary>
    /// <param name="process">The started child process.</param>
    /// <param name="initialPublicUrl">Optional pre-configured static URL.</param>
    /// <param name="afterStop">Optional cleanup callback invoked after stopping the process.</param>
    public ProcessTunnelSession(
        IRunningProcess process,
        string? initialPublicUrl,
        Func<CancellationToken, Task>? afterStop)
    {
        _process = process;
        _afterStop = afterStop;
        _publicUrls = new(string.IsNullOrWhiteSpace(initialPublicUrl) ? null : initialPublicUrl.Trim());
    }

    /// <inheritdoc/>
    public IObservable<string?> PublicUrls => _publicUrls;

    /// <inheritdoc/>
    public Task<int> Completion => _process.Completion;

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await _process.StopAsync(cancellationToken).ConfigureAwait(false);
        if (_afterStop is not null)
        {
            await _afterStop(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _process.DisposeAsync().ConfigureAwait(false);
        if (_afterStop is not null)
        {
            try
            {
                await _afterStop(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best-effort post-stop reset.
            }
        }

        _publicUrls.Dispose();
    }

    /// <summary>Inspects an output line from the tunnel CLI and publishes any newly discovered HTTPS URL.</summary>
    /// <param name="line">The emitted output line.</param>
    internal void ObserveOutputLine(string line)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var extracted = TunnelExecutableLocator.TryExtractPublicHttpsUrl(line);
        if (extracted is not null && !string.Equals(_publicUrls.Value, extracted, StringComparison.OrdinalIgnoreCase))
        {
            _publicUrls.OnNext(extracted);
        }
    }
}
