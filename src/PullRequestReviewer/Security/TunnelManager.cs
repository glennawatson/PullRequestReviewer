// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Security;

/// <summary>
/// Manages interchangeable <see cref="IRemoteAccessProvider"/> implementations, auto-shutoff timers,
/// one-click service sharing, and emergency lockdown with <see cref="ReactiveUI.Primitives"/> status signals.
/// </summary>
[DebuggerDisplay("TunnelManager: {Current.State} ({Current.ActiveProvider})")]
public sealed class TunnelManager : IAsyncDisposable
{
    /// <summary>Maximum minutes allowed for an automatic tunnel shutoff window.</summary>
    private const int MaxAutoCloseMinutes = 1440;

    /// <summary>Grace period in seconds when tearing down an active tunnel during disposal.</summary>
    private const int DisposeTimeoutSeconds = 5;

    /// <summary>Brief wait window in milliseconds to capture a fast quick-tunnel URL during Share.</summary>
    private const int UrlDiscoveryWaitMilliseconds = 4000;

    /// <summary>Polling slice in milliseconds while waiting for URL discovery.</summary>
    private const int UrlPollStepMilliseconds = 100;

    /// <summary>Audit actor name representing the direct local PC owner.</summary>
    private const string LocalOwnerActor = "local-owner";

    /// <summary>Tunnel configuration.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Invite token and remote access gate service.</summary>
    private readonly InviteTokenService _inviteService;

    /// <summary>Security audit log.</summary>
    private readonly SecurityAuditLog _auditLog;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Registered remote access providers keyed by <see cref="TunnelProviderKind"/>.</summary>
    private readonly Dictionary<TunnelProviderKind, IRemoteAccessProvider> _providers;

    /// <summary>Replays the current tunnel status snapshot to subscribers.</summary>
    private readonly BehaviorSignal<TunnelStatusSnapshot> _status = new(TunnelStatusSnapshot.Stopped);

    /// <summary>Serializes open/close transitions.</summary>
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    /// <summary>Currently running tunnel session, if any.</summary>
    private IRemoteAccessSession? _activeSession;

    /// <summary>Subscription observing public URL updates from <see cref="_activeSession"/>.</summary>
    private IDisposable? _urlSubscription;

    /// <summary>Cancels the background auto-close monitor.</summary>
    private CancellationTokenSource? _autoCloseCts;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="TunnelManager"/> class with all built-in cross-platform providers.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    /// <param name="inviteService">The invite token service.</param>
    /// <param name="auditLog">The security audit log.</param>
    public TunnelManager(
        TunnelOptions options,
        ICommandRunner commandRunner,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog)
        : this(
            options,
            CreateDefaultProviders(options, commandRunner),
            inviteService,
            auditLog,
            TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TunnelManager"/> class with custom <see cref="IRemoteAccessProvider"/> instances.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="providers">The interchangeable remote access providers.</param>
    /// <param name="inviteService">The invite token service.</param>
    /// <param name="auditLog">The security audit log.</param>
    /// <param name="timeProvider">The clock provider.</param>
    public TunnelManager(
        TunnelOptions options,
        IEnumerable<IRemoteAccessProvider> providers,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(inviteService);
        ArgumentNullException.ThrowIfNull(auditLog);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options;
        _inviteService = inviteService;
        _auditLog = auditLog;
        _timeProvider = timeProvider;

        var map = new Dictionary<TunnelProviderKind, IRemoteAccessProvider>();
        foreach (var provider in providers)
        {
            map[provider.Kind] = provider;
        }

        _providers = map;
    }

    /// <summary>Gets the live <see cref="ReactiveUI.Primitives"/> status stream for the tunnel.</summary>
    public IObservable<TunnelStatusSnapshot> Status => _status;

    /// <summary>Gets the current tunnel status snapshot.</summary>
    public TunnelStatusSnapshot Current => _status.Value;

    /// <summary>Creates the built-in suite of cross-platform Windows and Linux remote access providers.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The process runner.</param>
    /// <returns>The built-in providers.</returns>
    public static IReadOnlyList<IRemoteAccessProvider> CreateDefaultProviders(
        TunnelOptions options,
        ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);

        return
        [
            new ExternalTunnelProvider(options),
            new NgrokTunnelProvider(options, commandRunner),
            new CloudflareTunnelProvider(options, commandRunner),
            new MicrosoftDevTunnelProvider(options, commandRunner),
            new TailscaleTunnelProvider(options, commandRunner, publicFunnel: false),
            new TailscaleTunnelProvider(options, commandRunner, publicFunnel: true),
            new FrpTunnelProvider(options, commandRunner),
            new SshReverseTunnelProvider(options, commandRunner),
            new OutboundRelayTunnelProvider(options),
        ];
    }

    /// <summary>Updates the advertised public base URL when running in External / Manual tunnel mode.</summary>
    /// <param name="publicBaseUrl">The external tunnel's HTTPS URL.</param>
    public void SetConfiguredPublicUrl(string? publicBaseUrl)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var normalized = string.IsNullOrWhiteSpace(publicBaseUrl) ? null : publicBaseUrl.Trim().TrimEnd('/');
        _status.OnNext(_status.Value with { PublicUrl = normalized });
    }

    /// <summary>Probes availability of every registered remote access provider on this machine.</summary>
    /// <returns>The provider availability list.</returns>
    public IReadOnlyList<TunnelProviderAvailability> ProbeProviders()
    {
        var results = new List<TunnelProviderAvailability>(_providers.Count);
        foreach (var provider in _providers.Values)
        {
            results.Add(provider.CheckAvailability());
        }

        results.Sort(static (left, right) => left.Provider.CompareTo(right.Provider));
        return results;
    }

    /// <summary>Starts the selected <see cref="IRemoteAccessProvider"/> and opens the remote access gate for invited guests.</summary>
    /// <param name="localOrigin">The local Kestrel loopback address to expose.</param>
    /// <param name="providerKind">Optional provider override; defaults to <see cref="TunnelOptions.DefaultProvider"/>.</param>
    /// <param name="autoCloseMinutes">Optional automatic shutoff duration in minutes.</param>
    /// <param name="cancellationToken">Cancels tunnel startup.</param>
    /// <returns>The updated tunnel status snapshot.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the requested provider is not registered.</exception>
    public async Task<TunnelStatusSnapshot> OpenAsync(
        Uri localOrigin,
        TunnelProviderKind? providerKind,
        int? autoCloseMinutes,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(localOrigin);

        var selectedKind = providerKind ?? _options.DefaultProvider;
        if (selectedKind == TunnelProviderKind.LocalOnly)
        {
            return await CloseAsync(revokeAllGuests: false, cancellationToken).ConfigureAwait(false);
        }

        if (!_providers.TryGetValue(selectedKind, out var provider))
        {
            throw new InvalidOperationException($"Remote access provider '{selectedKind}' is not registered.");
        }

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopLockedAsync(revokeGuests: false, cancellationToken).ConfigureAwait(false);
            return await StartProviderLockedAsync(provider, localOrigin, autoCloseMinutes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Executes the one-click Share workflow: opens the tunnel (if not already active), waits briefly for the public URL,
    /// and mints an expiring guest invitation token.
    /// </summary>
    /// <param name="localOrigin">The local Kestrel loopback address.</param>
    /// <param name="providerKind">Optional provider override.</param>
    /// <param name="guestLabel">Label for the invited user.</param>
    /// <param name="inviteTtl">Lifetime of the minted invitation.</param>
    /// <param name="maxUses">Maximum redemptions permitted for the invitation.</param>
    /// <param name="scopedRepository">Optional <c>owner/repo</c> scope limit.</param>
    /// <param name="cancellationToken">Cancels sharing setup.</param>
    /// <returns>The tunnel snapshot paired with the minted invite secret.</returns>
    public async Task<(TunnelStatusSnapshot Tunnel, MintedInviteToken Invite)> ShareServiceAsync(
        Uri localOrigin,
        TunnelProviderKind? providerKind,
        string guestLabel,
        TimeSpan inviteTtl,
        int maxUses,
        string? scopedRepository,
        CancellationToken cancellationToken)
    {
        var current = _status.Value;
        var requestedKind = providerKind ?? current.ActiveProvider ?? _options.DefaultProvider;
        if (requestedKind == TunnelProviderKind.LocalOnly)
        {
            requestedKind = _options.DefaultProvider == TunnelProviderKind.LocalOnly
                ? TunnelProviderKind.Cloudflared
                : _options.DefaultProvider;
        }

        if (current.State != TunnelRunState.Active || current.ActiveProvider != requestedKind)
        {
            current = await OpenAsync(localOrigin, requestedKind, null, cancellationToken).ConfigureAwait(false);
        }

        current = await WaitBrieflyForPublicUrlAsync(current, cancellationToken).ConfigureAwait(false);
        _inviteService.SetRemoteAccessEnabled(true);

        var minted = _inviteService.MintInvite(guestLabel, inviteTtl, maxUses, scopedRepository);
        _auditLog.Record(
            LocalOwnerActor,
            "invite",
            $"Shared service via {requestedKind} for '{guestLabel}' (invite {minted.Descriptor.InviteId}, maxUses={maxUses}).");

        return (current, minted);
    }

    /// <summary>Stops any running tunnel, closes the remote access gate, and optionally revokes all guest invites and sessions.</summary>
    /// <param name="revokeAllGuests">When <see langword="true"/>, revokes every active guest invite token and session.</param>
    /// <param name="cancellationToken">Cancels teardown wait.</param>
    /// <returns>The stopped tunnel status snapshot.</returns>
    public async Task<TunnelStatusSnapshot> CloseAsync(bool revokeAllGuests, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopLockedAsync(revokeAllGuests, cancellationToken).ConfigureAwait(false);
            _auditLog.Record(
                LocalOwnerActor,
                "tunnel",
                revokeAllGuests ? "Emergency lockdown executed: tunnel stopped and all invites revoked." : "Tunnel closed.");
            return _status.Value;
        }
        finally
        {
            _ = _lifecycleGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(DisposeTimeoutSeconds));
        await _lifecycleGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopLockedAsync(revokeGuests: true, cts.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = _lifecycleGate.Release();
            _lifecycleGate.Dispose();
            _status.Dispose();
        }
    }

    /// <summary>Starts <paramref name="provider"/> while holding <see cref="_lifecycleGate"/>.</summary>
    /// <param name="provider">Input provider value.</param>
    /// <param name="localOrigin">Input local origin value.</param>
    /// <param name="autoCloseMinutes">Input auto close minutes value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<TunnelStatusSnapshot> StartProviderLockedAsync(
        IRemoteAccessProvider provider,
        Uri localOrigin,
        int? autoCloseMinutes,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var effectiveMinutes = Math.Clamp(autoCloseMinutes ?? _options.AutoCloseMinutes, 1, MaxAutoCloseMinutes);
        var autoCloseAt = now.AddMinutes(effectiveMinutes);

        _status.OnNext(new(
            TunnelRunState.Starting,
            provider.Kind,
            PublicUrl: null,
            provider.SupportsServerSentEvents,
            StartedAt: now,
            AutoClosesAt: autoCloseAt,
            LastMessage: string.Create(CultureInfo.InvariantCulture, $"Starting {provider.DisplayName} for {localOrigin}...")));

        var session = await provider.OpenAsync(localOrigin, cancellationToken).ConfigureAwait(false);
        _activeSession = session;
        _inviteService.SetRemoteAccessEnabled(true);

        _urlSubscription = session.PublicUrls.Subscribe(url => OnDiscoveredUrl(provider, url));

        var autoCts = new CancellationTokenSource();
        _autoCloseCts = autoCts;
        _ = MonitorSessionAndAutoCloseAsync(session, provider, TimeSpan.FromMinutes(effectiveMinutes), autoCts.Token);

        if (_status.Value.State == TunnelRunState.Starting)
        {
            _status.OnNext(_status.Value with
            {
                State = TunnelRunState.Active,
                LastMessage = $"{provider.DisplayName} active (negotiating public HTTPS URL).",
            });
        }

        _auditLog.Record(LocalOwnerActor, "tunnel", $"Opened remote tunnel with provider {provider.Kind} (auto-close in {effectiveMinutes}m).");
        return _status.Value;
    }

    /// <summary>Updates the status signal when a provider announces its HTTPS endpoint.</summary>
    /// <param name="provider">Input provider value.</param>
    /// <param name="url">Input url value.</param>
    private void OnDiscoveredUrl(IRemoteAccessProvider provider, string? url)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var current = _status.Value;
        if (current.State == TunnelRunState.Stopped || current.ActiveProvider != provider.Kind)
        {
            return;
        }

        _status.OnNext(current with
        {
            State = TunnelRunState.Active,
            PublicUrl = url.TrimEnd('/'),
            LastMessage = $"Tunnel active at {url.TrimEnd('/')}",
        });
    }

    /// <summary>Polls briefly for an announced URL right after starting a quick tunnel.</summary>
    /// <param name="initial">Input initial value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private async Task<TunnelStatusSnapshot> WaitBrieflyForPublicUrlAsync(
        TunnelStatusSnapshot initial,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(initial.PublicUrl))
        {
            return initial;
        }

        for (var elapsed = 0; elapsed < UrlDiscoveryWaitMilliseconds; elapsed += UrlPollStepMilliseconds)
        {
            var latest = _status.Value;
            if (!string.IsNullOrWhiteSpace(latest.PublicUrl) || latest.State != TunnelRunState.Active)
            {
                return latest;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(UrlPollStepMilliseconds), _timeProvider, cancellationToken).ConfigureAwait(false);
        }

        return _status.Value;
    }

    /// <summary>Monitors the running tunnel for unexpected exit or automatic shutoff expiration.</summary>
    /// <param name="session">Input session value.</param>
    /// <param name="provider">Input provider value.</param>
    /// <param name="autoCloseDelay">Input auto close delay value.</param>
    /// <param name="monitorToken">Token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task MonitorSessionAndAutoCloseAsync(
        IRemoteAccessSession session,
        IRemoteAccessProvider provider,
        TimeSpan autoCloseDelay,
        CancellationToken monitorToken)
    {
        try
        {
            using var timer = new PeriodicTimer(autoCloseDelay, _timeProvider);
            var timerTask = timer.WaitForNextTickAsync(monitorToken).AsTask();
            var completed = await Task.WhenAny(session.Completion, timerTask).ConfigureAwait(false);

            if (monitorToken.IsCancellationRequested || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (completed == timerTask)
            {
                _ = await CloseAsync(revokeAllGuests: true, CancellationToken.None).ConfigureAwait(false);
                _status.OnNext(TunnelStatusSnapshot.Stopped with
                {
                    LastMessage = "Tunnel automatically closed after reaching its time limit; guest tokens were revoked.",
                });
                return;
            }

            var exitCode = await session.Completion.ConfigureAwait(false);
            if (!monitorToken.IsCancellationRequested && ReferenceEquals(_activeSession, session))
            {
                _inviteService.SetRemoteAccessEnabled(false);
                _status.OnNext(new(
                    TunnelRunState.Faulted,
                    provider.Kind,
                    PublicUrl: null,
                    provider.SupportsServerSentEvents,
                    StartedAt: null,
                    AutoClosesAt: null,
                    LastMessage: string.Create(CultureInfo.InvariantCulture, $"{provider.DisplayName} exited ({exitCode}); remote access locked.")));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal teardown cancellation.
        }
    }

    /// <summary>Stops the active session and resets state while holding <see cref="_lifecycleGate"/>.</summary>
    /// <param name="revokeGuests"><see langword="true"/> to enable revoke guests; otherwise, <see langword="false"/>.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task StopLockedAsync(bool revokeGuests, CancellationToken cancellationToken)
    {
        _inviteService.SetRemoteAccessEnabled(false, revokeGuests);

        if (_autoCloseCts is not null)
        {
            await _autoCloseCts.CancelAsync().ConfigureAwait(false);
            _autoCloseCts.Dispose();
            _autoCloseCts = null;
        }

        _urlSubscription?.Dispose();
        _urlSubscription = null;

        var session = _activeSession;
        _activeSession = null;

        if (session is not null)
        {
            try
            {
                await session.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // DisposeAsync handles final cleanup.
            }
            finally
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }

        var message = revokeGuests
            ? "Remote tunnel closed and all guest invites revoked."
            : "Remote tunnel closed (loopback only).";
        _status.OnNext(TunnelStatusSnapshot.Stopped with { LastMessage = message });
    }
}
