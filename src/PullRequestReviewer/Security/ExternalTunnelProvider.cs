// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Security;

/// <summary>Opens the guest interface for an externally managed tunnel (manual <c>ngrok</c>, <c>cloudflared</c>, <c>zrok</c> or <c>pangolin</c>).</summary>
[DebuggerDisplay("ExternalTunnelProvider: Url={_options.ConfiguredPublicUrl}")]
public sealed class ExternalTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Tunnel configuration.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Initializes a new instance of the <see cref="ExternalTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    public ExternalTunnelProvider(TunnelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.External;

    /// <inheritdoc/>
    public string DisplayName => "External / Manual Tunnel (bring your own tunnel targeting the guest port)";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability() =>
        new(
            Kind,
            DisplayName,
            IsAvailable: true,
            SupportsServerSentEvents,
            _options.ConfiguredPublicUrl,
            "Point any external tunnel at the local Guest Port and optionally set Public Base URL for invite links.");

    /// <inheritdoc/>
    public Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IRemoteAccessSession>(new ManualSession(_options.ConfiguredPublicUrl));
    }

    /// <summary>In-memory session keeping the guest port open until closed by the owner.</summary>
    private sealed class ManualSession : IRemoteAccessSession
    {
        /// <summary>Public URL signal.</summary>
        private readonly BehaviorSignal<string?> _publicUrls;

        /// <summary>Completion source resolved on Stop.</summary>
        private readonly TaskCompletionSource<int> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Atomic disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="ManualSession"/> class.</summary>
        /// <param name="configuredPublicUrl">Input configured public url value.</param>
        public ManualSession(string? configuredPublicUrl) =>
            _publicUrls = new(string.IsNullOrWhiteSpace(configuredPublicUrl) ? null : configuredPublicUrl.Trim());

        /// <inheritdoc/>
        public IObservable<string?> PublicUrls => _publicUrls;

        /// <inheritdoc/>
        public Task<int> Completion => _completion.Task;

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken)
        {
            _ = _completion.TrySetResult(0);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _ = _completion.TrySetResult(0);
                _publicUrls.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}
