// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary>Manages the active <see cref="ITunnelSession"/> and exposes reactive status and log observables.</summary>
[DebuggerDisplay("TunnelHost: Open={Current.IsOpen}, Provider={Current.Provider}")]
public sealed class TunnelHost : IAsyncDisposable
{
    /// <summary>Replay capacity for tunnel and CLI auth log lines.</summary>
    private const int LogReplayCapacity = 256;

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _processRunner;

    /// <summary>Registered providers keyed by <see cref="TunnelKind"/>.</summary>
    private readonly Dictionary<TunnelKind, ITunnelProvider> _providers;

    /// <summary>Serializes start/stop transitions.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Current tunnel status signal.</summary>
    private readonly BehaviorSignal<TunnelStatus> _status = new(TunnelStatus.Closed);

    /// <summary>Replayed tunnel log lines.</summary>
    private readonly ReplaySignal<string> _logs = new(LogReplayCapacity, TimeSpan.MaxValue);

    /// <summary>Currently running tunnel session, if any.</summary>
    private ITunnelSession? _activeSession;

    /// <summary>Forwards active session logs into <see cref="_logs"/>.</summary>
    private IDisposable? _sessionLogSubscription;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="TunnelHost"/> class with all built-in providers.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    public TunnelHost(ReviewerSettingsStore settingsStore, IProcessRunner processRunner)
        : this(settingsStore, processRunner, providers: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TunnelHost"/> class.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="providers">Registered providers; when null, registers all built-in providers.</param>
    public TunnelHost(
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner,
        IEnumerable<ITunnelProvider>? providers)
        : this(settingsStore, processRunner, providers, guestOrigin: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TunnelHost"/> class.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="providers">Registered providers; when null, registers all built-in providers.</param>
    /// <param name="guestOrigin">Loopback origin of the running collaborator listener; when null, it is built from the settings at construction.</param>
    public TunnelHost(
        ReviewerSettingsStore settingsStore,
        IProcessRunner processRunner,
        IEnumerable<ITunnelProvider>? providers,
        Uri? guestOrigin)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(processRunner);

        _settingsStore = settingsStore;
        _processRunner = processRunner;
        _providers = IndexProviders(providers ?? CreateBuiltInProviders(processRunner));

        // Fixed at start-up: a port edited in the settings later must never move a tunnel onto the owner listener.
        GuestOrigin = guestOrigin ?? BuildGuestOrigin(settingsStore.Current);
    }

    /// <summary>Gets the current tunnel status snapshot.</summary>
    public TunnelStatus Current => _status.Value;

    /// <summary>Gets an observable stream emitting the current tunnel status and every change.</summary>
    public IObservable<TunnelStatus> Status => _status;

    /// <summary>Gets a replayed observable stream of tunnel and authorization CLI output lines.</summary>
    public IObservable<string> Logs => _logs;

    /// <summary>Gets the loopback origin of the collaborator listener that every tunnel forwards to.</summary>
    public Uri GuestOrigin { get; }

    /// <summary>Creates the built-in cross-platform <see cref="ITunnelProvider"/> implementations.</summary>
    /// <param name="runner">Process runner.</param>
    /// <returns>Built-in tunnel providers.</returns>
    public static IReadOnlyList<ITunnelProvider> CreateBuiltInProviders(IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return
        [
            new ManualTunnelProvider(),
            new CloudflareTunnelProvider(runner),
            new NgrokTunnelProvider(runner),
            new DevTunnelProvider(runner),
            new TailscaleTunnelProvider(runner, publicFunnel: false),
            new TailscaleTunnelProvider(runner, publicFunnel: true),
        ];
    }

    /// <summary>Builds the loopback origin of the collaborator listener, the only place a tunnel may forward to.</summary>
    /// <param name="settings">Current settings.</param>
    /// <returns><c>http://127.0.0.1:&lt;guest port&gt;</c>.</returns>
    public static Uri BuildGuestOrigin(ReviewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{settings.EffectiveGuestListenPort}"));
    }

    /// <summary>Inspects installation and capability metadata for all registered tunnel providers.</summary>
    /// <returns>Provider capability descriptions.</returns>
    public IReadOnlyList<TunnelProviderInfo> GetProviders()
    {
        var tunnelSettings = _settingsStore.Current.Tunnel;
        var list = new List<TunnelProviderInfo>(_providers.Count);
        foreach (var provider in _providers.Values)
        {
            list.Add(new(
                provider.Kind,
                provider.DisplayName,
                provider.IsInstalled(tunnelSettings),
                provider.SupportsPersistentUrl,
                provider.RequiresAccount,
                provider.BuildAuthorizeCommand(tunnelSettings) is not null));
        }

        list.Sort(static (a, b) => a.Kind.CompareTo(b.Kind));
        return list;
    }

    /// <summary>Starts the selected tunnel provider, always targeting the collaborator listener, closing any previous session first.</summary>
    /// <param name="kindOverride">Optional provider override; defaults to <see cref="TunnelSettings.Provider"/>.</param>
    /// <param name="cancellationToken">Cancels tunnel startup.</param>
    /// <returns>Updated <see cref="TunnelStatus"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the requested provider is unknown.</exception>
    public async Task<TunnelStatus> StartAsync(
        TunnelKind? kindOverride,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        // Tunnels never get the owner port: every request arriving through one lands on the collaborator listener,
        // where Admin Mode does not exist and a session cookie is required.
        var localOrigin = GuestOrigin;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);

            var tunnelSettings = _settingsStore.Current.Tunnel;
            var kind = kindOverride ?? tunnelSettings.Provider;
            if (!_providers.TryGetValue(kind, out var provider))
            {
                throw new InvalidOperationException($"No tunnel provider is registered for '{kind}'.");
            }

            _logs.OnNext($"[Tunnel] Starting {provider.DisplayName} -> {localOrigin}...");
            var session = await provider.StartAsync(localOrigin, tunnelSettings, cancellationToken).ConfigureAwait(false);
            _activeSession = session;
            _sessionLogSubscription = session.Logs.Subscribe(_logs);

            var message = session.PublicUri is { } pub
                ? $"Sharing active via {provider.DisplayName}: {pub}"
                : $"Sharing active via {provider.DisplayName}.";
            var next = new TunnelStatus(true, kind, session.PublicUri, message);
            _status.OnNext(next);
            return next;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Stops any active tunnel session and returns to localhost-only mode.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Closed <see cref="TunnelStatus"/>.</returns>
    public async Task<TunnelStatus> StopAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);
            _logs.OnNext("[Tunnel] Stopped sharing. Listening on localhost only.");
            _status.OnNext(TunnelStatus.Closed);
            return TunnelStatus.Closed;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Runs the provider's token registration or device-code login CLI command and streams output to <see cref="Logs"/>.</summary>
    /// <param name="kind">Target provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Process result from the provider CLI.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the provider does not support CLI authorization.</exception>
    public async Task<ProcessResult> AuthorizeProviderAsync(TunnelKind kind, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var tunnelSettings = _settingsStore.Current.Tunnel;
        if (!_providers.TryGetValue(kind, out var provider)
            || provider.BuildAuthorizeCommand(tunnelSettings) is not { } spec)
        {
            throw new InvalidOperationException($"Provider '{kind}' does not have an authorization CLI command.");
        }

        _logs.OnNext($"[Tunnel Auth] Running {spec.FileName} {string.Join(' ', spec.Arguments)}...");
        return await _processRunner.RunAsync(spec, _logs, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopInternalAsync().ConfigureAwait(false);
        _status.Dispose();
        _logs.Dispose();
        _gate.Dispose();
    }

    /// <summary>Indexes providers by <see cref="ITunnelProvider.Kind"/>.</summary>
    /// <param name="providers">Providers to index.</param>
    /// <returns>Lookup dictionary.</returns>
    private static Dictionary<TunnelKind, ITunnelProvider> IndexProviders(IEnumerable<ITunnelProvider> providers)
    {
        var map = new Dictionary<TunnelKind, ITunnelProvider>();
        foreach (var provider in providers)
        {
            map[provider.Kind] = provider;
        }

        return map;
    }

    /// <summary>Disposes the active session under <see cref="_gate"/>.</summary>
    /// <returns>A task representing teardown.</returns>
    private async ValueTask StopInternalAsync()
    {
        _sessionLogSubscription?.Dispose();
        _sessionLogSubscription = null;

        if (_activeSession is not { } session)
        {
            return;
        }

        _activeSession = null;
        await session.DisposeAsync().ConfigureAwait(false);
    }
}
