// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary><see cref="ITunnelProvider"/> for a user-managed external tunnel forwarding traffic to localhost.</summary>
[DebuggerDisplay("ManualTunnelProvider")]
public sealed class ManualTunnelProvider : ITunnelProvider
{
    /// <inheritdoc />
    public TunnelKind Kind => TunnelKind.Manual;

    /// <inheritdoc />
    public string DisplayName => "Manual External Tunnel";

    /// <inheritdoc />
    public bool SupportsPersistentUrl => true;

    /// <inheritdoc />
    public bool RequiresAccount => false;

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsInstalled(TunnelSettings settings) => true;

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings) => null;

    /// <inheritdoc />
    public Task<ITunnelSession> StartAsync(
        Uri localOrigin,
        TunnelSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        ArgumentNullException.ThrowIfNull(settings);

        var publicUri = TunnelSessionHelpers.TryParseConfiguredUri(settings.PublicBaseUrl) ?? localOrigin;
        return Task.FromResult<ITunnelSession>(new ManualSession(publicUri));
    }

    /// <summary>In-memory session representing an externally operated tunnel.</summary>
    private sealed class ManualSession : ITunnelSession
    {
        /// <summary>Active signal.</summary>
        private readonly BehaviorSignal<bool> _active = new(true);

        /// <summary>Log signal.</summary>
        private readonly ReplaySignal<string> _logs = new(16, TimeSpan.MaxValue);

        /// <summary>Disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="ManualSession"/> class.</summary>
        /// <param name="publicUri">Public or fallback URI.</param>
        public ManualSession(Uri publicUri)
        {
            PublicUri = publicUri;
            _logs.OnNext($"Manual tunnel mode ready at {publicUri}");
        }

        /// <inheritdoc />
        public TunnelKind Kind => TunnelKind.Manual;

        /// <inheritdoc />
        public Uri? PublicUri { get; }

        /// <inheritdoc />
        public IObservable<bool> IsActive => _active;

        /// <inheritdoc />
        public IObservable<string> Logs => _logs;

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _active.OnNext(false);
                _logs.OnCompleted();
                _active.Dispose();
                _logs.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}
