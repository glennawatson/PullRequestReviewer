// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.Security;
using ReactiveUI.Binding.Observables;

namespace PullRequestReviewer.Web.ViewModels;

/// <summary>ReactiveUI view model for owner-only Admin Mode: what may be reviewed, the coding agent, tunnels, invites and the audit log.</summary>
[DebuggerDisplay("AdminViewModel: Owners={AllowedOwners.Count}, Agent={Agent.Kind}, Tunnel={TunnelKind}")]
public sealed partial class AdminViewModel : ReactiveObject, IDisposable
{
    /// <summary>Maximum tunnel log lines buffered in Admin Mode.</summary>
    private const int MaxTunnelLogLines = 250;

    /// <summary>Maximum audit entries shown in Admin Mode.</summary>
    private const int MaxAuditEntries = 200;

    /// <summary>Default invite lifetime in days.</summary>
    private const int DefaultInviteDays = 7;

    /// <summary>Longest GitHub user or organisation name.</summary>
    private const int MaxOwnerNameChars = 39;

    /// <summary>Longest GitHub repository name.</summary>
    private const int MaxRepositoryNameChars = 100;

    /// <summary>Audit category for owner actions.</summary>
    private const string AuditCategory = "admin";

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _settingsStore;

    /// <summary>Repository index triggered after saving allowed owners.</summary>
    private readonly RepositoryIndex _repositoryIndex;

    /// <summary>Review dispatcher queried for installed agent binaries.</summary>
    private readonly PullRequestReviewDispatcher _dispatcher;

    /// <summary>Tunnel host managing provider sessions and CLI logins.</summary>
    private readonly TunnelHost _tunnelHost;

    /// <summary>Invite gate minting and revoking collaborator links.</summary>
    private readonly InviteGate _inviteGate;

    /// <summary>Security audit log.</summary>
    private readonly SecurityAuditLog _auditLog;

    /// <summary>View model subscriptions.</summary>
    private readonly MultipleDisposable _subscriptions = [];

    /// <summary>Synchronizes the log buffers.</summary>
    private readonly Lock _logLock = new();

    /// <summary>Mutable buffer backing <see cref="TunnelLogLines"/>.</summary>
    private readonly List<string> _tunnelLogBuffer = [];

    /// <summary>Mutable buffer backing <see cref="AuditEntries"/>, oldest first.</summary>
    private readonly List<AuditEntry> _auditBuffer = [];

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="AdminViewModel"/> class.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="repositoryIndex">Repository catalog.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="auditLog">Security audit log.</param>
    private AdminViewModel(
        ReviewerSettingsStore settingsStore,
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        TunnelHost tunnelHost,
        InviteGate inviteGate,
        SecurityAuditLog auditLog)
    {
        _settingsStore = settingsStore;
        _repositoryIndex = repositoryIndex;
        _dispatcher = dispatcher;
        _tunnelHost = tunnelHost;
        _inviteGate = inviteGate;
        _auditLog = auditLog;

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

    /// <summary>Gets or sets single repositories allowed on their own (<c>owner/repo</c>).</summary>
    [Reactive]
    public partial IReadOnlyList<string> AllowedRepositories { get; set; } = [];

    /// <summary>Gets or sets the pending <c>owner/repo</c> to add.</summary>
    [Reactive]
    public partial string NewRepository { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether collaborators may review private repositories.</summary>
    [Reactive]
    public partial bool AllowGuestPrivateRepositories { get; set; }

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

    /// <summary>Gets the coding agent and review sandbox settings.</summary>
    public AgentSetupViewModel Agent { get; } = new();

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

    /// <summary>Gets or sets recent security audit entries, newest first.</summary>
    [Reactive]
    public partial IReadOnlyList<AuditEntry> AuditEntries { get; set; } = [];

    /// <summary>Gets or sets active collaborator invitations.</summary>
    [Reactive]
    public partial IReadOnlyList<InviteRecord> Invites { get; set; } = [];

    /// <summary>Gets or sets the collaborator label for a newly minted invite.</summary>
    [Reactive]
    public partial string InviteLabel { get; set; } = "teammate";

    /// <summary>Gets or sets how many days a new invite lasts (1 to 30).</summary>
    [Reactive]
    public partial int InviteDays { get; set; } = DefaultInviteDays;

    /// <summary>Gets or sets the most recently minted collaborator invite URL.</summary>
    [Reactive]
    public partial string? LatestInviteUrl { get; set; }

    /// <summary>Gets or sets the latest status banner text.</summary>
    [Reactive]
    public partial string? StatusMessage { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="StatusMessage"/> is an error.</summary>
    [Reactive]
    public partial bool IsError { get; set; }

    /// <summary>Gets the longest lifetime an invite may have, in days.</summary>
    public int MaxInviteDays => (int)InviteGate.MaximumInviteLifetime.TotalDays;

    /// <summary>Gets the loopback address every tunnel forwards to.</summary>
    public Uri GuestOrigin => _tunnelHost.GuestOrigin;

    /// <summary>Gets the command adding <see cref="NewOwner"/> to <see cref="AllowedOwners"/>.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AddOwnerCommand { get; private set; } = null!;

    /// <summary>Gets the command removing an owner from <see cref="AllowedOwners"/>.</summary>
    public ReactiveCommand<string, RxVoid> RemoveOwnerCommand { get; private set; } = null!;

    /// <summary>Gets the command adding <see cref="NewRepository"/> to <see cref="AllowedRepositories"/>.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AddRepositoryCommand { get; private set; } = null!;

    /// <summary>Gets the command removing a repository from <see cref="AllowedRepositories"/>.</summary>
    public ReactiveCommand<string, RxVoid> RemoveRepositoryCommand { get; private set; } = null!;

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

    /// <summary>Gets the command minting a new collaborator invite link.</summary>
    public ReactiveCommand<RxVoid, string> MintInviteCommand { get; private set; } = null!;

    /// <summary>Gets the command revoking a single invite by ID.</summary>
    public ReactiveCommand<string, bool> RevokeInviteCommand { get; private set; } = null!;

    /// <summary>Gets the command revoking all invites and collaborator sessions.</summary>
    public ReactiveCommand<RxVoid, RxVoid> RevokeAllInvitesCommand { get; private set; } = null!;

    /// <summary>Creates and wires an <see cref="AdminViewModel"/> instance.</summary>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="repositoryIndex">Repository catalog.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>Initialized view model.</returns>
    public static AdminViewModel Create(
        ReviewerSettingsStore settingsStore,
        RepositoryIndex repositoryIndex,
        PullRequestReviewDispatcher dispatcher,
        TunnelHost tunnelHost,
        InviteGate inviteGate,
        SecurityAuditLog auditLog)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(repositoryIndex);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(tunnelHost);
        ArgumentNullException.ThrowIfNull(inviteGate);
        ArgumentNullException.ThrowIfNull(auditLog);

        var vm = new AdminViewModel(settingsStore, repositoryIndex, dispatcher, tunnelHost, inviteGate, auditLog);
        vm.WireReactivePipelines();
        return vm;
    }

    /// <summary>Builds a <see cref="ReviewerSettings"/> snapshot from the form, keeping fields the form does not edit (such as ports).</summary>
    /// <returns>Settings snapshot.</returns>
    public ReviewerSettings BuildSettingsSnapshot() =>
        _settingsStore.Current with
        {
            AllowedOwners = [.. AllowedOwners],
            AllowedRepositories = [.. AllowedRepositories],
            AllowGuestPrivateRepositories = AllowGuestPrivateRepositories,
            LocalLocations = [.. LocalLocations],
            GitHubToken = NullIfBlank(GitHubToken),
            Agent = Agent.Build(),
            Tunnel = new(
                TunnelKind,
                NullIfBlank(PublicBaseUrl),
                NullIfBlank(CloudflareTunnelToken),
                SplitTokens(CloudflareAllowedEmailsText, ','),
                NullIfBlank(NgrokAuthToken),
                NullIfBlank(NgrokDomain),
                NullIfBlank(NgrokOAuthProvider),
                DevTunnelAuthMode,
                NullIfBlank(DevTunnelOrganization),
                DevTunnelUseGitHubLogin),
        };

    /// <summary>Builds the setup guide shown at the top of Admin, from what is saved and running now.</summary>
    /// <returns>Steps in the order a new owner should do them.</returns>
    public IReadOnlyList<SetupStep> BuildSetupSteps()
    {
        var hasScope = AllowedOwners.Count > 0 || AllowedRepositories.Count > 0;
        var sandboxed = Agent.ContainerEnabled;
        return
        [
            new(
                "Choose what can be reviewed",
                hasScope ? "Done. Only the listed organisations and repositories can be reviewed." : "Add an organisation or a repository, then save.",
                "section-scope",
                hasScope,
                IsOptional: false),
            new(
                "Pick a coding agent",
                DescribeAgentStep(),
                "section-agent",
                IsSelectedAgentInstalled,
                IsOptional: false),
            new(
                "Isolate each review",
                sandboxed ? "Each review runs in a fresh, locked-down container." : "Recommended: turn on the review sandbox so each review gets its own container.",
                "section-sandbox",
                sandboxed,
                IsOptional: false),
            new(
                "Share with collaborators",
                TunnelStatus.IsOpen ? "The tunnel is open." : "Optional: open a tunnel when someone else needs to ask for a review.",
                "section-sharing",
                TunnelStatus.IsOpen,
                IsOptional: true),
            new(
                "Invite someone",
                Invites.Count > 0 ? "Invites are active. Revoke them when they are no longer needed." : "Optional: create an invite link for each collaborator.",
                "section-invites",
                Invites.Count > 0,
                IsOptional: true),
        ];
    }

    /// <summary>Describes the coding agent step of the setup guide.</summary>
    /// <returns>What is ready, or what to install.</returns>
    public string DescribeAgentStep()
    {
        var name = AgentLabels.For(Agent.Kind);
        if (IsSelectedAgentInstalled)
        {
            return Agent.ContainerEnabled ? $"{name} runs from the container image; the container CLI is installed." : $"{name} is installed.";
        }

        return Agent.ContainerEnabled
            ? $"Install the container CLI '{Agent.Engine}', or change it in Review sandbox."
            : $"Install {name}, or turn on the review sandbox and use an agent image.";
    }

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

    /// <summary>Checks that <paramref name="name"/> only uses the characters GitHub allows in user, organisation and repository names.</summary>
    /// <param name="name">Candidate name.</param>
    /// <param name="maxChars">Longest allowed length.</param>
    /// <param name="allowDots">Whether <c>.</c> and <c>_</c> are allowed (repository names only).</param>
    /// <returns><see langword="true"/> when valid.</returns>
    private static bool IsValidGitHubName(string name, int maxChars, bool allowDots)
    {
        if (name.Length == 0 || name.Length > maxChars)
        {
            return false;
        }

        foreach (var ch in name)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '-' && !(allowDots && ch is '.' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns <paramref name="items"/> plus <paramref name="candidate"/> unless it is already present.</summary>
    /// <param name="items">Current items.</param>
    /// <param name="candidate">Item to add.</param>
    /// <returns>Updated list.</returns>
    private static IReadOnlyList<string> AddDistinct(IReadOnlyList<string> items, string candidate)
    {
        foreach (var existing in items)
        {
            if (string.Equals(existing, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return items;
            }
        }

        return [.. items, candidate];
    }

    /// <summary>Returns <paramref name="items"/> without <paramref name="value"/>.</summary>
    /// <param name="items">Current items.</param>
    /// <param name="value">Item to remove.</param>
    /// <returns>Updated list.</returns>
    private static List<string> RemoveIgnoringCase(IReadOnlyList<string> items, string value)
    {
        var next = new List<string>(items.Count);
        foreach (var item in items)
        {
            if (!string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
            {
                next.Add(item);
            }
        }

        return next;
    }

    /// <summary>Groups the agent settings that decide whether the agent can run.</summary>
    /// <param name="kind">Agent kind.</param>
    /// <param name="exe">Executable override.</param>
    /// <param name="inContainer">Whether reviews run in a container.</param>
    /// <param name="engine">Container CLI.</param>
    /// <returns>The grouped values.</returns>
    private static (AgentKind Kind, string Exe, bool InContainer, string Engine) ToAgentState(AgentKind kind, string exe, bool inContainer, string engine) =>
        (kind, exe, inContainer, engine);

    /// <summary>Watches one <see cref="Agent"/> property: its value now, then its new value after each change, skipping repeats.</summary>
    /// <typeparam name="T">Property type.</typeparam>
    /// <param name="propertyName">Property name, as raised in change notifications.</param>
    /// <param name="read">Reads the property.</param>
    /// <returns>Observable of the property's values.</returns>
    private PropertyObservable<T> WatchAgent<T>(string propertyName, Func<AgentSetupViewModel, T> read) =>
        new(Agent, propertyName, source => read((AgentSetupViewModel)source), distinctUntilChanged: true);

    /// <summary>Wires reactive commands and service observables.</summary>
    private void WireReactivePipelines()
    {
        AddOwnerCommand = ReactiveCommand.Create(AddOwnerCore);
        RemoveOwnerCommand = ReactiveCommand.Create<string>(owner => AllowedOwners = RemoveIgnoringCase(AllowedOwners, owner));
        AddRepositoryCommand = ReactiveCommand.Create(AddRepositoryCore);
        RemoveRepositoryCommand = ReactiveCommand.Create<string>(slug => AllowedRepositories = RemoveIgnoringCase(AllowedRepositories, slug));
        AddLocationCommand = ReactiveCommand.Create(AddLocationCore);
        RemoveLocationCommand = ReactiveCommand.Create<LocalRepoLocation>(RemoveLocationCore);
        SaveSettingsCommand = ReactiveCommand.CreateFromTask(SaveSettingsCoreAsync);
        AuthorizeProviderCommand = ReactiveCommand.CreateFromTask(AuthorizeProviderCoreAsync);
        StartSharingCommand = ReactiveCommand.CreateFromTask(StartSharingCoreAsync);
        StopSharingCommand = ReactiveCommand.CreateFromTask(StopSharingCoreAsync);
        MintInviteCommand = ReactiveCommand.Create(MintInviteCore);
        RevokeInviteCommand = ReactiveCommand.Create<string, bool>(RevokeInviteCore);
        RevokeAllInvitesCommand = ReactiveCommand.Create(RevokeAllInvitesCore);

        RegisterCommandsForDisposal();

        _subscriptions.Add(_tunnelHost.Status.Subscribe(status => TunnelStatus = status));
        _subscriptions.Add(_tunnelHost.Logs.Subscribe(AppendTunnelLog));
        _subscriptions.Add(_inviteGate.Invites.Subscribe(list => Invites = list));
        _subscriptions.Add(_auditLog.Entries.Subscribe(AppendAuditEntry));

        // Agent settings live in their own view model; re-announce them so the Admin page and setup guide refresh.
        _subscriptions.Add(Agent.Changed.Subscribe(_ => this.RaisePropertyChanged(nameof(Agent))));

        // Agent never changes, so its own properties are watched directly.
        var agentState = CombineLatestObservable.Create(
            WatchAgent(nameof(AgentSetupViewModel.Kind), static a => a.Kind),
            WatchAgent(nameof(AgentSetupViewModel.ExecutablePath), static a => a.ExecutablePath),
            WatchAgent(nameof(AgentSetupViewModel.ContainerEnabled), static a => a.ContainerEnabled),
            WatchAgent(nameof(AgentSetupViewModel.Engine), static a => a.Engine),
            ToAgentState);
        _subscriptions.Add(agentState
            .Subscribe(state => IsSelectedAgentInstalled = _dispatcher.IsAgentInstalled(
                state.Kind,
                AgentSettings.Default with
                {
                    Kind = state.Kind,
                    ExecutablePath = NullIfBlank(state.Exe),
                    Container = AgentContainerSettings.Default with { Enabled = state.InContainer, Engine = NullIfBlank(state.Engine) ?? AgentContainerSettings.Default.Engine },
                })));
    }

    /// <summary>Tracks all commands inside <see cref="_subscriptions"/>.</summary>
    private void RegisterCommandsForDisposal()
    {
        _subscriptions.Add(AddOwnerCommand);
        _subscriptions.Add(RemoveOwnerCommand);
        _subscriptions.Add(AddRepositoryCommand);
        _subscriptions.Add(RemoveRepositoryCommand);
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
        AllowedRepositories = [.. settings.RepositoryAllowList];
        AllowGuestPrivateRepositories = settings.AllowGuestPrivateRepositories;
        LocalLocations = [.. settings.LocalLocations];
        GitHubToken = settings.GitHubToken ?? string.Empty;
        Agent.Load(settings.Agent);
        LoadTunnelSettings(settings.Tunnel);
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
    }

    /// <summary>Adds <see cref="NewOwner"/> when it is a valid GitHub name.</summary>
    private void AddOwnerCore()
    {
        var candidate = NewOwner.Trim();
        if (!IsValidGitHubName(candidate, MaxOwnerNameChars, allowDots: false))
        {
            SetError("Enter a GitHub user or organisation name: letters, digits and hyphens only.");
            return;
        }

        AllowedOwners = AddDistinct(AllowedOwners, candidate);
        NewOwner = string.Empty;
        ClearStatus();
    }

    /// <summary>Adds <see cref="NewRepository"/> when it is a valid <c>owner/repo</c>.</summary>
    private void AddRepositoryCore()
    {
        if (!RepositoryMatcher.TryParseRepositorySlug(NewRepository, out var owner, out var repo)
            || !IsValidGitHubName(owner, MaxOwnerNameChars, allowDots: false)
            || !IsValidGitHubName(repo, MaxRepositoryNameChars, allowDots: true))
        {
            SetError("Enter a single repository as owner/repo, for example reactiveui/ReactiveUI.");
            return;
        }

        AllowedRepositories = AddDistinct(AllowedRepositories, $"{owner}/{repo}");
        NewRepository = string.Empty;
        ClearStatus();
    }

    /// <summary>Adds a new <see cref="LocalRepoLocation"/> entry.</summary>
    private void AddLocationCore()
    {
        var target = NewLocationTarget.Trim();
        var path = NewLocationPath.Trim();
        if (ReviewerSettingsValidator.DescribeLocalFolderProblem(target, path) is { } problem)
        {
            SetError(problem);
            return;
        }

        LocalLocations = [.. LocalLocations, new(target, path)];
        NewLocationTarget = string.Empty;
        NewLocationPath = string.Empty;
        ClearStatus();
    }

    /// <summary>Removes <paramref name="location"/> from <see cref="LocalLocations"/>.</summary>
    /// <param name="location">Location mapping to remove.</param>
    private void RemoveLocationCore(LocalRepoLocation location)
    {
        var next = new List<LocalRepoLocation>(LocalLocations.Count);
        foreach (var item in LocalLocations)
        {
            if (item != location)
            {
                next.Add(item);
            }
        }

        LocalLocations = next;
    }

    /// <summary>Saves current settings to disk, records the change and refreshes provider diagnostics.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved settings snapshot.</returns>
    private async Task<ReviewerSettings> SaveSettingsCoreAsync(CancellationToken cancellationToken)
    {
        if (Agent.DescribeProblem() is { } problem)
        {
            SetError($"Agent settings were not saved: {problem}");
            return _settingsStore.Current;
        }

        if (ReviewerSettingsValidator.DescribeProblem(BuildSettingsSnapshot()) is { } settingsProblem)
        {
            SetError($"Settings were not saved: {settingsProblem}");
            return _settingsStore.Current;
        }

        var saved = await SaveAndAuditAsync(cancellationToken).ConfigureAwait(false);
        Providers = _tunnelHost.GetProviders();
        ClearStatus();
        StatusMessage = $"Saved settings to {_settingsStore.FilePath}.";

        // The refresh runs after the save returns, so a slow GitHub does not hold up saving; it never faults.
        _ = RefreshRepositoriesAfterSaveAsync();
        return saved;
    }

    /// <summary>Refreshes the repository list after a save, telling the owner when it fails.</summary>
    /// <returns>A task that completes when the refresh has finished; it never faults.</returns>
    private async Task RefreshRepositoriesAfterSaveAsync()
    {
        try
        {
            _ = await _repositoryIndex.SyncAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // This includes the app shutting down mid-refresh; a message on a closed page is harmless.
            SetError($"Saved settings, but the repository list could not be refreshed: {ex.Message}");
        }
    }

    /// <summary>Saves settings and executes the selected tunnel provider's CLI authorization command.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>CLI process result.</returns>
    private async Task<ProcessResult> AuthorizeProviderCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            ClearStatus();
            _ = await SaveAndAuditAsync(cancellationToken).ConfigureAwait(false);
            Providers = _tunnelHost.GetProviders();
            var result = await _tunnelHost.AuthorizeProviderAsync(TunnelKind, cancellationToken).ConfigureAwait(false);
            Audit("tunnel.authorize", result.Succeeded ? AuditOutcomes.Success : AuditOutcomes.Failure, TunnelKind.ToString(), $"exit code {result.ExitCode}");
            IsError = !result.Succeeded;
            StatusMessage = result.Succeeded
                ? $"{TunnelKind} CLI authorization completed."
                : $"{TunnelKind} authorization exited with code {result.ExitCode}. Check the tunnel log below.";
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetError(ex.Message);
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
            ClearStatus();
            var saved = await SaveAndAuditAsync(cancellationToken).ConfigureAwait(false);
            var status = await _tunnelHost.StartAsync(saved.Tunnel.Provider, cancellationToken).ConfigureAwait(false);
            Audit("tunnel.start", AuditOutcomes.Success, status.PublicUri?.ToString(), $"{status.Provider} -> {_tunnelHost.GuestOrigin}");
            StatusMessage = status.Message;
            return status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit("tunnel.start", AuditOutcomes.Failure, TunnelKind.ToString(), ex.Message);
            SetError($"Tunnel start failed: {ex.Message}");
            return _tunnelHost.Current;
        }
    }

    /// <summary>Stops the active tunnel session.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Closed tunnel status.</returns>
    private async Task<TunnelStatus> StopSharingCoreAsync(CancellationToken cancellationToken)
    {
        var closed = await _tunnelHost.StopAsync(cancellationToken).ConfigureAwait(false);
        Audit("tunnel.stop", AuditOutcomes.Success, target: null, detail: null);
        ClearStatus();
        StatusMessage = closed.Message;
        return closed;
    }

    /// <summary>Mints a collaborator invite URL using the active tunnel or configured public URL.</summary>
    /// <returns>Minted collaborator invite URL.</returns>
    private string MintInviteCore()
    {
        var days = Math.Clamp(InviteDays, 1, MaxInviteDays);
        var (record, secretToken) = _inviteGate.MintInvite(InviteLabel, TimeSpan.FromDays(days));
        var url = RequestAccessHelpers.BuildInviteUrl(_tunnelHost.Current, _settingsStore.Current, _tunnelHost.GuestOrigin, secretToken);
        Audit("invite.mint", AuditOutcomes.Success, $"invite:{record.Id} ({record.Label})", string.Create(CultureInfo.InvariantCulture, $"expires {record.ExpiresAt:u}"));
        LatestInviteUrl = url;
        ClearStatus();
        StatusMessage = string.Create(CultureInfo.InvariantCulture, $"Invite for {record.Label} is ready and lasts {days} days. Send it privately; anyone holding it can sign in until you revoke it.");
        return url;
    }

    /// <summary>Revokes one invite and every session redeemed from it.</summary>
    /// <param name="inviteId">Invite ID.</param>
    /// <returns><see langword="true"/> when removed.</returns>
    private bool RevokeInviteCore(string inviteId)
    {
        var removed = _inviteGate.RevokeInvite(inviteId);
        Audit("invite.revoke", removed ? AuditOutcomes.Success : AuditOutcomes.Failure, $"invite:{inviteId}", detail: null);
        return removed;
    }

    /// <summary>Revokes every invite and session.</summary>
    private void RevokeAllInvitesCore()
    {
        _inviteGate.RevokeAll();
        Audit("invite.revoke_all", AuditOutcomes.Success, target: null, detail: null);
        LatestInviteUrl = null;
        ClearStatus();
        StatusMessage = "Revoked all collaborator invitations and active sessions.";
    }

    /// <summary>Saves the form and records what the owner made available.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved settings.</returns>
    private async Task<ReviewerSettings> SaveAndAuditAsync(CancellationToken cancellationToken)
    {
        var saved = await _settingsStore.SaveAsync(BuildSettingsSnapshot(), cancellationToken).ConfigureAwait(false);
        var owners = string.Join(", ", saved.AllowedOwners);
        var repositories = string.Join(", ", saved.RepositoryAllowList);
        var agentPlace = saved.Agent.RunsInContainer
            ? $"container {saved.Agent.Container!.Engine} {saved.Agent.Container.Image} network {saved.Agent.Container.Network ?? "default"}"
            : "host";
        Audit(
            "settings.save",
            AuditOutcomes.Success,
            target: null,
            $"owners [{owners}], repositories [{repositories}], guest private repos {saved.AllowGuestPrivateRepositories}, agent {saved.Agent.Kind} on {agentPlace}, tunnel {saved.Tunnel.Provider}");
        return saved;
    }

    /// <summary>Records an owner action.</summary>
    /// <param name="action">Action.</param>
    /// <param name="outcome">Outcome.</param>
    /// <param name="target">What it affected.</param>
    /// <param name="detail">Extra context.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Audit(string action, string outcome, string? target, string? detail) =>
        _auditLog.Record(AuditCategory, action, outcome, "owner", "owner-port", target, detail);

    /// <summary>Shows <paramref name="message"/> as an error.</summary>
    /// <param name="message">Message.</param>
    private void SetError(string message)
    {
        IsError = true;
        StatusMessage = message;
    }

    /// <summary>Clears the status banner.</summary>
    private void ClearStatus()
    {
        IsError = false;
        StatusMessage = null;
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

    /// <summary>Adds an audit entry to <see cref="AuditEntries"/>, newest first.</summary>
    /// <param name="entry">Audit entry.</param>
    private void AppendAuditEntry(AuditEntry entry)
    {
        AuditEntry[] snapshot;
        lock (_logLock)
        {
            if (_auditBuffer.Count >= MaxAuditEntries)
            {
                _auditBuffer.RemoveAt(0);
            }

            _auditBuffer.Add(entry);
            snapshot = [.. _auditBuffer];
        }

        Array.Reverse(snapshot);
        AuditEntries = snapshot;
    }
}
