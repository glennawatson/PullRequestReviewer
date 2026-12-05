// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.ViewModels;

/// <summary>ReactiveUI view model for owner-only Admin Mode (allowed orgs, local folders, coding agent, tunnel authorization, and invites).</summary>
[DebuggerDisplay("AdminViewModel: Owners={AllowedOwners.Count}, Agent={AgentKind}, Tunnel={TunnelKind}")]
public sealed partial class AdminViewModel : ReactiveObject, IDisposable
{
    /// <summary>Maximum tunnel log lines buffered in Admin Mode.</summary>
    private const int MaxTunnelLogLines = 250;

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Repository index triggered after saving allowed owners.</summary>
    private readonly RepositoryIndex _repositoryIndex;

    /// <summary>Review dispatcher queried for installed agent binaries.</summary>
    private readonly PullRequestReviewDispatcher _dispatcher;

    /// <summary>Tunnel host managing provider sessions and CLI logins.</summary>
    private readonly TunnelHost _tunnelHost;

    /// <summary>Invite gate minting and revoking guest links.</summary>
    private readonly InviteGate _inviteGate;

    /// <summary>View model subscriptions.</summary>
    private readonly MultipleDisposable _subscriptions = [];

    /// <summary>Synchronizes <see cref="_tunnelLogBuffer"/> updates.</summary>
    private readonly Lock _logLock = new();

    /// <summary>Mutable buffer backing <see cref="TunnelLogLines"/>.</summary>
    private readonly List<string> _tunnelLogBuffer = [];

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="AdminViewModel"/> class.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="repositoryIndex">Repository catalog.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="inviteGate">Invite gate.</param>
    private AdminViewModel(
        ReviewerSettingsStore settingsStore,
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        TunnelHost tunnelHost,
        InviteGate inviteGate)
    {
        _settingsStore = settingsStore;
        _repositoryIndex = repositoryIndex;
        _dispatcher = dispatcher;
        _tunnelHost = tunnelHost;
        _inviteGate = inviteGate;

        LoadFromSettings(settingsStore.Current);
        Providers = tunnelHost.GetProviders();
        TunnelStatus = tunnelHost.Current;
        Invites = inviteGate.CurrentInvites;
    }

    /// <summary>Gets or sets the allowed GitHub organisations and personal usernames.</summary>
    [Reactive]
    public partial IReadOnlyList<string> AllowedOwners { get; set; } = [];

    /// <summary>Gets or sets the pending owner login to add.</summary>
    [Reactive]
    public partial string NewOwner { get; set; } = string.Empty;

    /// <summary>Gets or sets the mapped local repository directories.</summary>
    [Reactive]
    public partial IReadOnlyList<LocalRepoLocation> LocalLocations { get; set; } = [];

    /// <summary>Gets or sets the pending local mapping target (<c>owner</c> or <c>owner/repo</c>).</summary>
    [Reactive]
    public partial string NewLocationTarget { get; set; } = string.Empty;

    /// <summary>Gets or sets the pending local mapping directory path.</summary>
    [Reactive]
    public partial string NewLocationPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional GitHub token override.</summary>
    [Reactive]
    public partial string GitHubToken { get; set; } = string.Empty;

    /// <summary>Gets or sets the localhost listen port.</summary>
    [Reactive]
    public partial int ListenPort { get; set; } = ReviewerSettings.DefaultListenPort;

    /// <summary>Gets or sets the selected coding CLI agent family.</summary>
    [Reactive]
    public partial AgentKind AgentKind { get; set; } = AgentKind.ClaudeCode;

    /// <summary>Gets or sets the optional model identifier passed to the agent.</summary>
    [Reactive]
    public partial string AgentModel { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional explicit executable path for the coding agent.</summary>
    [Reactive]
    public partial string AgentExecutablePath { get; set; } = string.Empty;

    /// <summary>Gets or sets whitespace-separated extra CLI flags passed to the coding agent.</summary>
    [Reactive]
    public partial string AgentExtraArgsText { get; set; } = string.Empty;

    /// <summary>Gets or sets the per-review timeout in minutes.</summary>
    [Reactive]
    public partial int AgentTimeoutMinutes { get; set; } = 30;

    /// <summary>Gets or sets a value indicating whether the selected coding agent binary is detected on disk.</summary>
    [Reactive]
    public partial bool IsSelectedAgentInstalled { get; set; }

    /// <summary>Gets or sets the selected tunnel provider kind.</summary>
    [Reactive]
    public partial TunnelKind TunnelKind { get; set; } = TunnelKind.Cloudflare;

    /// <summary>Gets or sets the public base URL for manual or named tunnels.</summary>
    [Reactive]
    public partial string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional Cloudflare Named Tunnel token.</summary>
    [Reactive]
    public partial string CloudflareTunnelToken { get; set; } = string.Empty;

    /// <summary>Gets or sets comma-separated Cloudflare Zero Trust emails.</summary>
    [Reactive]
    public partial string CloudflareAllowedEmailsText { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional Ngrok auth token.</summary>
    [Reactive]
    public partial string NgrokAuthToken { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional persistent Ngrok domain.</summary>
    [Reactive]
    public partial string NgrokDomain { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional Ngrok OAuth provider (<c>github</c>, <c>google</c>, <c>microsoft</c>).</summary>
    [Reactive]
    public partial string NgrokOAuthProvider { get; set; } = string.Empty;

    /// <summary>Gets or sets the Microsoft Dev Tunnel edge authentication mode.</summary>
    [Reactive]
    public partial DevTunnelAuthMode DevTunnelAuthMode { get; set; } = DevTunnelAuthMode.AnonymousWithAppInvite;

    /// <summary>Gets or sets the Entra organisation identifier for Dev Tunnel org access.</summary>
    [Reactive]
    public partial string DevTunnelOrganization { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether <c>devtunnel user login</c> uses GitHub instead of Entra.</summary>
    [Reactive]
    public partial bool DevTunnelUseGitHubLogin { get; set; } = true;

    /// <summary>Gets or sets capability and install info for all tunnel providers.</summary>
    [Reactive]
    public partial IReadOnlyList<TunnelProviderInfo> Providers { get; set; } = [];

    /// <summary>Gets or sets the current tunnel status.</summary>
    [Reactive]
    public partial TunnelStatus TunnelStatus { get; set; } = TunnelStatus.Closed;

    /// <summary>Gets or sets live tunnel and CLI login output lines.</summary>
    [Reactive]
    public partial IReadOnlyList<string> TunnelLogLines { get; set; } = [];

    /// <summary>Gets or sets active and redeemed invitations.</summary>
    [Reactive]
    public partial IReadOnlyList<InviteRecord> Invites { get; set; } = [];

    /// <summary>Gets or sets the guest label for a newly minted invite.</summary>
    [Reactive]
    public partial string InviteLabel { get; set; } = "teammate";

    /// <summary>Gets or sets the validity window in minutes for a newly minted invite.</summary>
    [Reactive]
    public partial int InviteMinutes { get; set; } = TunnelSettings.DefaultInviteMinutes;

    /// <summary>Gets or sets the most recently minted single-use invite URL.</summary>
    [Reactive]
    public partial string? LatestInviteUrl { get; set; }

    /// <summary>Gets or sets the latest status banner text.</summary>
    [Reactive]
    public partial string? StatusMessage { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="StatusMessage"/> is an error.</summary>
    [Reactive]
    public partial bool IsError { get; set; }

    /// <summary>Gets the command adding <see cref="NewOwner"/> to <see cref="AllowedOwners"/>.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AddOwnerCommand { get; private set; } = null!;

    /// <summary>Gets the command removing an owner from <see cref="AllowedOwners"/>.</summary>
    public ReactiveCommand<string, RxVoid> RemoveOwnerCommand { get; private set; } = null!;

    /// <summary>Gets the command adding a local folder mapping.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AddLocationCommand { get; private set; } = null!;

    /// <summary>Gets the command removing a local folder mapping.</summary>
    public ReactiveCommand<LocalRepoLocation, RxVoid> RemoveLocationCommand { get; private set; } = null!;

    /// <summary>Gets the command persisting settings to disk and syncing repositories.</summary>
    public ReactiveCommand<RxVoid, ReviewerSettings> SaveSettingsCommand { get; private set; } = null!;

    /// <summary>Gets the command running the selected tunnel provider's CLI login/token registration command.</summary>
    public ReactiveCommand<RxVoid, ProcessResult> AuthorizeProviderCommand { get; private set; } = null!;

    /// <summary>Gets the command saving settings and starting the selected tunnel provider.</summary>
    public ReactiveCommand<RxVoid, TunnelStatus> StartSharingCommand { get; private set; } = null!;

    /// <summary>Gets the command stopping the active tunnel session.</summary>
    public ReactiveCommand<RxVoid, TunnelStatus> StopSharingCommand { get; private set; } = null!;

    /// <summary>Gets the command minting a new single-use invite link.</summary>
    public ReactiveCommand<RxVoid, string> MintInviteCommand { get; private set; } = null!;

    /// <summary>Gets the command revoking a single invite by ID.</summary>
    public ReactiveCommand<string, bool> RevokeInviteCommand { get; private set; } = null!;

    /// <summary>Gets the command revoking all invites and guest sessions.</summary>
    public ReactiveCommand<RxVoid, RxVoid> RevokeAllInvitesCommand { get; private set; } = null!;

    /// <summary>Creates and wires an <see cref="AdminViewModel"/> instance.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="repositoryIndex">Repository catalog.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <returns>Initialized view model.</returns>
    public static AdminViewModel Create(
        ReviewerSettingsStore settingsStore,
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        TunnelHost tunnelHost,
        InviteGate inviteGate)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(repositoryIndex);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(tunnelHost);
        ArgumentNullException.ThrowIfNull(inviteGate);

        var vm = new AdminViewModel(settingsStore, repositoryIndex, dispatcher, tunnelHost, inviteGate);
        vm.WireReactivePipelines();
        return vm;
    }

    /// <summary>Builds an immutable <see cref="ReviewerSettings"/> snapshot from the current form fields.</summary>
    /// <returns>Constructed settings record.</returns>
    public ReviewerSettings BuildSettingsSnapshot() =>
        new()
        {
            AllowedOwners = [.. AllowedOwners],
            LocalLocations = [.. LocalLocations],
            GitHubToken = NullIfBlank(GitHubToken),
            ListenPort = ListenPort > 0 ? ListenPort : ReviewerSettings.DefaultListenPort,
            Agent = new()
            {
                Kind = AgentKind,
                Model = NullIfBlank(AgentModel),
                ExecutablePath = NullIfBlank(AgentExecutablePath),
                ExtraArguments = SplitTokens(AgentExtraArgsText, ' '),
                TimeoutMinutes = Math.Max(1, AgentTimeoutMinutes),
            },
            Tunnel = new()
            {
                Provider = TunnelKind,
                PublicBaseUrl = NullIfBlank(PublicBaseUrl),
                CloudflareTunnelToken = NullIfBlank(CloudflareTunnelToken),
                CloudflareAllowedEmails = SplitTokens(CloudflareAllowedEmailsText, ','),
                NgrokAuthToken = NullIfBlank(NgrokAuthToken),
                NgrokDomain = NullIfBlank(NgrokDomain),
                NgrokOAuthProvider = NullIfBlank(NgrokOAuthProvider),
                DevTunnelAuth = DevTunnelAuthMode,
                DevTunnelOrganization = NullIfBlank(DevTunnelOrganization),
                DevTunnelUseGitHubLogin = DevTunnelUseGitHubLogin,
                InviteExpiryMinutes = Math.Max(1, InviteMinutes),
            },
        };

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _subscriptions.Dispose();
    }

    /// <summary>Normalizes blank strings to <see langword="null"/>.</summary>
    /// <param name="value">Input string.</param>
    /// <returns>Trimmed string or <see langword="null"/>.</returns>
    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Splits delimited text into trimmed non-empty tokens.</summary>
    /// <param name="raw">Delimited text.</param>
    /// <param name="separator">Separator character.</param>
    /// <returns>Trimmed token array.</returns>
    private static string[] SplitTokens(string? raw, char separator) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Wires reactive commands and service observables.</summary>
    private void WireReactivePipelines()
    {
        AddOwnerCommand = ReactiveCommand.Create(AddOwnerCore);
        RemoveOwnerCommand = ReactiveCommand.Create<string>(RemoveOwnerCore);
        AddLocationCommand = ReactiveCommand.Create(AddLocationCore);
        RemoveLocationCommand = ReactiveCommand.Create<LocalRepoLocation>(RemoveLocationCore);
        SaveSettingsCommand = ReactiveCommand.CreateFromTask(SaveSettingsCoreAsync);
        AuthorizeProviderCommand = ReactiveCommand.CreateFromTask(AuthorizeProviderCoreAsync);
        StartSharingCommand = ReactiveCommand.CreateFromTask(StartSharingCoreAsync);
        StopSharingCommand = ReactiveCommand.CreateFromTask(StopSharingCoreAsync);
        MintInviteCommand = ReactiveCommand.Create(MintInviteCore);
        RevokeInviteCommand = ReactiveCommand.Create<string, bool>(_inviteGate.RevokeInvite);
        RevokeAllInvitesCommand = ReactiveCommand.Create(() =>
        {
            _inviteGate.RevokeAll();
            LatestInviteUrl = null;
            StatusMessage = "Revoked all invitations and guest sessions.";
        });

        RegisterCommandsForDisposal();

        _subscriptions.Add(_tunnelHost.Status.Subscribe(status => TunnelStatus = status));
        _subscriptions.Add(_tunnelHost.Logs.Subscribe(AppendTunnelLog));
        _subscriptions.Add(_inviteGate.Invites.Subscribe(list => Invites = list));

        _subscriptions.Add(this.WhenAnyValue(
                static x => x.AgentKind,
                static x => x.AgentExecutablePath,
                static (kind, exe) => (Kind: kind, Exe: exe))
            .Subscribe(pair => IsSelectedAgentInstalled = _dispatcher.IsAgentInstalled(
                pair.Kind,
                new() { Kind = pair.Kind, ExecutablePath = NullIfBlank(pair.Exe) })));
    }

    /// <summary>Tracks all commands inside <see cref="_subscriptions"/>.</summary>
    private void RegisterCommandsForDisposal()
    {
        _subscriptions.Add(AddOwnerCommand);
        _subscriptions.Add(RemoveOwnerCommand);
        _subscriptions.Add(AddLocationCommand);
        _subscriptions.Add(RemoveLocationCommand);
        _subscriptions.Add(SaveSettingsCommand);
        _subscriptions.Add(AuthorizeProviderCommand);
        _subscriptions.Add(StartSharingCommand);
        _subscriptions.Add(StopSharingCommand);
        _subscriptions.Add(MintInviteCommand);
        _subscriptions.Add(RevokeInviteCommand);
        _subscriptions.Add(RevokeAllInvitesCommand);
    }

    /// <summary>Populates view model fields from a <see cref="ReviewerSettings"/> snapshot.</summary>
    /// <param name="settings">Settings snapshot.</param>
    private void LoadFromSettings(ReviewerSettings settings)
    {
        AllowedOwners = [.. settings.AllowedOwners];
        LocalLocations = [.. settings.LocalLocations];
        GitHubToken = settings.GitHubToken ?? string.Empty;
        ListenPort = settings.ListenPort;
        LoadAgentSettings(settings.Agent);
        LoadTunnelSettings(settings.Tunnel);
    }

    /// <summary>Populates coding agent fields from <paramref name="agent"/>.</summary>
    /// <param name="agent">Agent settings.</param>
    private void LoadAgentSettings(AgentSettings agent)
    {
        AgentKind = agent.Kind;
        AgentModel = agent.Model ?? string.Empty;
        AgentExecutablePath = agent.ExecutablePath ?? string.Empty;
        AgentExtraArgsText = string.Join(' ', agent.ExtraArguments);
        AgentTimeoutMinutes = agent.TimeoutMinutes;
    }

    /// <summary>Populates tunnel fields from <paramref name="tunnel"/>.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    private void LoadTunnelSettings(TunnelSettings tunnel)
    {
        TunnelKind = tunnel.Provider;
        PublicBaseUrl = tunnel.PublicBaseUrl ?? string.Empty;
        CloudflareTunnelToken = tunnel.CloudflareTunnelToken ?? string.Empty;
        CloudflareAllowedEmailsText = string.Join(", ", tunnel.CloudflareAllowedEmails);
        NgrokAuthToken = tunnel.NgrokAuthToken ?? string.Empty;
        NgrokDomain = tunnel.NgrokDomain ?? string.Empty;
        NgrokOAuthProvider = tunnel.NgrokOAuthProvider ?? string.Empty;
        DevTunnelAuthMode = tunnel.DevTunnelAuth;
        DevTunnelOrganization = tunnel.DevTunnelOrganization ?? string.Empty;
        DevTunnelUseGitHubLogin = tunnel.DevTunnelUseGitHubLogin;
        InviteMinutes = tunnel.InviteExpiryMinutes;
    }

    /// <summary>Adds <see cref="NewOwner"/> if non-empty and not already listed.</summary>
    private void AddOwnerCore()
    {
        var candidate = NewOwner.Trim();
        if (candidate.Length == 0)
        {
            return;
        }

        foreach (var existing in AllowedOwners)
        {
            if (!string.Equals(existing, candidate, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            NewOwner = string.Empty;
            return;
        }

        AllowedOwners = [.. AllowedOwners, candidate];
        NewOwner = string.Empty;
    }

    /// <summary>Removes <paramref name="owner"/> from <see cref="AllowedOwners"/>.</summary>
    /// <param name="owner">Owner login to remove.</param>
    private void RemoveOwnerCore(string owner)
    {
        var next = new List<string>(AllowedOwners.Count);
        foreach (var item in AllowedOwners)
        {
            if (string.Equals(item, owner, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            next.Add(item);
        }

        AllowedOwners = next;
    }

    /// <summary>Adds a new <see cref="LocalRepoLocation"/> entry.</summary>
    private void AddLocationCore()
    {
        var target = NewLocationTarget.Trim();
        var path = NewLocationPath.Trim();
        if (target.Length == 0 || path.Length == 0)
        {
            return;
        }

        LocalLocations = [.. LocalLocations, new(target, path)];
        NewLocationTarget = string.Empty;
        NewLocationPath = string.Empty;
    }

    /// <summary>Removes <paramref name="location"/> from <see cref="LocalLocations"/>.</summary>
    /// <param name="location">Location mapping to remove.</param>
    private void RemoveLocationCore(LocalRepoLocation location)
    {
        var next = new List<LocalRepoLocation>(LocalLocations.Count);
        foreach (var item in LocalLocations)
        {
            if (item == location)
            {
                continue;
            }

            next.Add(item);
        }

        LocalLocations = next;
    }

    /// <summary>Saves current settings to disk and refreshes provider diagnostics.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved settings snapshot.</returns>
    private async Task<ReviewerSettings> SaveSettingsCoreAsync(CancellationToken cancellationToken)
    {
        IsError = false;
        var saved = await _settingsStore.SaveAsync(BuildSettingsSnapshot(), cancellationToken).ConfigureAwait(false);
        Providers = _tunnelHost.GetProviders();
        StatusMessage = $"Saved settings to {_settingsStore.FilePath}.";
        _ = _repositoryIndex.SyncAsync(CancellationToken.None);
        return saved;
    }

    /// <summary>Saves settings and executes the selected tunnel provider's CLI authorization command.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>CLI process result.</returns>
    private async Task<ProcessResult> AuthorizeProviderCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsError = false;
            _ = await _settingsStore.SaveAsync(BuildSettingsSnapshot(), cancellationToken).ConfigureAwait(false);
            Providers = _tunnelHost.GetProviders();
            var result = await _tunnelHost.AuthorizeProviderAsync(TunnelKind, cancellationToken).ConfigureAwait(false);
            IsError = !result.Succeeded;
            StatusMessage = result.Succeeded
                ? $"{TunnelKind} CLI authorization completed."
                : $"{TunnelKind} authorization exited with code {result.ExitCode}. Check the tunnel log below.";
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IsError = true;
            StatusMessage = ex.Message;
            return new(-1, string.Empty, ex.Message);
        }
    }

    /// <summary>Saves settings and opens external sharing via <see cref="TunnelKind"/>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated tunnel status.</returns>
    private async Task<TunnelStatus> StartSharingCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsError = false;
            var saved = await _settingsStore.SaveAsync(BuildSettingsSnapshot(), cancellationToken).ConfigureAwait(false);
            var localOrigin = RequestAccessHelpers.BuildLocalOrigin(saved);
            var status = await _tunnelHost.StartAsync(localOrigin, saved.Tunnel.Provider, cancellationToken).ConfigureAwait(false);
            StatusMessage = status.Message;
            return status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IsError = true;
            StatusMessage = $"Tunnel start failed: {ex.Message}";
            return _tunnelHost.Current;
        }
    }

    /// <summary>Stops the active tunnel session.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Closed tunnel status.</returns>
    private async Task<TunnelStatus> StopSharingCoreAsync(CancellationToken cancellationToken)
    {
        var closed = await _tunnelHost.StopAsync(cancellationToken).ConfigureAwait(false);
        IsError = false;
        StatusMessage = closed.Message;
        return closed;
    }

    /// <summary>Mints a single-use invite URL using the active tunnel or configured public URL.</summary>
    /// <returns>Minted single-use invite URL.</returns>
    private string MintInviteCore()
    {
        var (_, secretToken) = _inviteGate.MintInvite(InviteLabel, TimeSpan.FromMinutes(Math.Max(1, InviteMinutes)));
        var url = RequestAccessHelpers.BuildInviteUrl(_tunnelHost.Current, _settingsStore.Current, secretToken);
        LatestInviteUrl = url;
        IsError = false;
        StatusMessage = "Minted single-use invite link. Copy and send it to your reviewer.";
        return url;
    }

    /// <summary>Appends a line to <see cref="TunnelLogLines"/> safely across threads.</summary>
    /// <param name="line">Tunnel log line.</param>
    private void AppendTunnelLog(string line)
    {
        IReadOnlyList<string> snapshot;
        lock (_logLock)
        {
            if (_tunnelLogBuffer.Count >= MaxTunnelLogLines)
            {
                _tunnelLogBuffer.RemoveAt(0);
            }

            _tunnelLogBuffer.Add(line);
            snapshot = [.. _tunnelLogBuffer];
        }

        TunnelLogLines = snapshot;
    }
}
