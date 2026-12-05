// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Setup guide, list editing, sharing and invite tests for <see cref="AdminViewModel"/>.</summary>
public sealed partial class AdminViewModelTests
{
    /// <summary>Most tunnel log lines kept.</summary>
    private const int MaxTunnelLogLines = 250;

    /// <summary>Most audit entries kept.</summary>
    private const int MaxAuditEntries = 200;

    /// <summary>An owner name one character too long.</summary>
    private const int TooLongOwner = 40;

    /// <summary>A repository name one character too long.</summary>
    private const int TooLongRepository = 101;

    /// <summary>Folders mapped in the local folder test.</summary>
    private const int MappedFolders = 2;

    /// <summary>Organisation used by the tests.</summary>
    private const string Org = "reactiveui";

    /// <summary>Longest wait for the repository refresh that follows a save.</summary>
    private static readonly TimeSpan RefreshWait = TimeSpan.FromSeconds(5);

    /// <summary>How often to check whether the refresh has finished.</summary>
    private static readonly TimeSpan RefreshPoll = TimeSpan.FromMilliseconds(20);

    /// <summary>Gets the path of a program that exists on every platform.</summary>
    private static string ExistingProgram => Environment.ProcessPath!;

    /// <summary>Verifies the setup guide reports what is missing, then what is done, and the agent step names what to install.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildSetupSteps_ReflectsProgress(CancellationToken cancellationToken)
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;
        vm.Agent.ExecutablePath = Path.Combine(Path.GetTempPath(), "prr-missing-agent");

        var fresh = vm.BuildSetupSteps();
        var missingHost = vm.DescribeAgentStep();
        vm.Agent.ContainerEnabled = true;
        vm.Agent.Engine = "prr-missing-engine";
        var missingEngine = vm.DescribeAgentStep();
        vm.Agent.Engine = ExistingProgram;
        var containerReady = vm.DescribeAgentStep();
        vm.Agent.ContainerEnabled = false;
        vm.Agent.ExecutablePath = ExistingProgram;
        var hostReady = vm.DescribeAgentStep();

        vm.NewOwner = Org;
        _ = await vm.AddOwnerCommand.Execute();
        vm.Agent.ContainerEnabled = true;
        _ = await vm.StartSharingCommand.Execute();
        _ = await vm.MintInviteCommand.Execute();
        var done = vm.BuildSetupSteps();

        await Assert.That(CountDone(fresh)).IsEqualTo(0);
        await Assert.That(missingHost).StartsWith("Install Claude Code");
        await Assert.That(missingEngine).Contains("prr-missing-engine");
        await Assert.That(containerReady).Contains("container image");
        await Assert.That(hostReady).IsEqualTo("Claude Code is installed.");
        await Assert.That(CountDone(done)).IsEqualTo(done.Count);
        await Assert.That(done[0].Anchor).IsEqualTo("section-scope");
        await Assert.That(vm.GuestOrigin).IsEqualTo(services.TunnelHost.GuestOrigin);
        _ = await vm.StopSharingCommand.Execute();
        await Assert.That(vm.TunnelStatus.IsOpen).IsFalse();
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Verifies names are added once ignoring case, removed ignoring case, and length and character rules apply.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OwnersAndRepositories_AddOnceAndRemove()
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;

        foreach (var owner in new[] { Org, "ReactiveUI", "a.b", "a_b", new string('a', TooLongOwner) })
        {
            vm.NewOwner = owner;
            _ = await vm.AddOwnerCommand.Execute();
        }

        foreach (var repository in new[] { "reactiveui/my.repo_x", "ReactiveUI/My.Repo_X", $"{Org}/{new string('r', TooLongRepository)}" })
        {
            vm.NewRepository = repository;
            _ = await vm.AddRepositoryCommand.Execute();
        }

        await Assert.That(vm.AllowedOwners).IsEquivalentTo([Org]);
        await Assert.That(vm.AllowedRepositories).IsEquivalentTo(["reactiveui/my.repo_x"]);

        vm.NewOwner = "glennawatson";
        _ = await vm.AddOwnerCommand.Execute();
        _ = await vm.RemoveOwnerCommand.Execute("REACTIVEUI");
        _ = await vm.RemoveRepositoryCommand.Execute("REACTIVEUI/MY.REPO_X");

        await Assert.That(vm.AllowedOwners).IsEquivalentTo(["glennawatson"]);
        await Assert.That(vm.AllowedRepositories.Count).IsEqualTo(0);
    }

    /// <summary>Verifies a local folder must exist before it is mapped, and a mapping can be removed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LocalLocations_ValidateAddAndRemove()
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;
        var folder = Directory.CreateTempSubdirectory("prr-admin-loc-").FullName;
        try
        {
            vm.NewLocationTarget = Org;
            vm.NewLocationPath = Path.Combine(folder, "missing");
            _ = await vm.AddLocationCommand.Execute();
            await Assert.That(vm.IsError).IsTrue();
            await Assert.That(vm.LocalLocations.Count).IsEqualTo(0);

            vm.NewLocationPath = $" {folder} ";
            _ = await vm.AddLocationCommand.Execute();
            vm.NewLocationTarget = "reactiveui/ReactiveUI";
            vm.NewLocationPath = folder;
            _ = await vm.AddLocationCommand.Execute();
            await Assert.That(vm.IsError).IsFalse();
            await Assert.That(vm.LocalLocations.Count).IsEqualTo(MappedFolders);

            _ = await vm.RemoveLocationCommand.Execute(vm.LocalLocations[0]);
            await Assert.That(vm.LocalLocations.Count).IsEqualTo(1);
            await Assert.That(vm.NewLocationPath).IsEmpty();
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    /// <summary>Verifies saving refuses bad agent or tunnel settings, and records where the agent runs.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SaveSettings_RefusesProblemsAndAuditsSandbox()
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;

        vm.Agent.TimeoutMinutes = int.MaxValue;
        _ = await vm.SaveSettingsCommand.Execute();
        await Assert.That(vm.StatusMessage).StartsWith("Agent settings were not saved");

        vm.Agent.TimeoutMinutes = AgentSettings.DefaultTimeoutMinutes;
        vm.PublicBaseUrl = "ftp://reviews.example.com";
        _ = await vm.SaveSettingsCommand.Execute();
        await Assert.That(vm.StatusMessage).StartsWith("Settings were not saved");

        vm.PublicBaseUrl = string.Empty;
        vm.CloudflareAllowedEmailsText = "dev@example.com, ops@example.com";
        vm.Agent.ContainerEnabled = true;
        vm.Agent.Engine = " ";
        var saved = await vm.SaveSettingsCommand.Execute();
        vm.Agent.NetworkMode = SandboxNetworkMode.AllowList;
        _ = await vm.SaveSettingsCommand.Execute();

        await Assert.That(saved.Tunnel.CloudflareAllowedEmails).IsEquivalentTo(["dev@example.com", "ops@example.com"]);
        await Assert.That(services.Audited.Exists(static e => e.Detail!.Contains("network default", StringComparison.Ordinal))).IsTrue();
        await Assert.That(services.Audited.Exists(static e => e.Detail!.Contains("network prr-agents", StringComparison.Ordinal))).IsTrue();
        await Assert.That(vm.StatusMessage).StartsWith("Saved settings to ");
    }

    /// <summary>
    /// Verifies that when GitHub refuses the repository refresh that follows a save, the owner is told the settings
    /// were saved but the repository list was not refreshed, instead of the failure being lost.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SaveSettings_RefreshRefused_ReportsIt(CancellationToken cancellationToken)
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;
        services.GitHubStatus = HttpStatusCode.Unauthorized;
        vm.NewOwner = Org;
        _ = await vm.AddOwnerCommand.Execute();

        _ = await vm.SaveSettingsCommand.Execute();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(RefreshWait);
        using var timer = new PeriodicTimer(RefreshPoll);
        while (!vm.IsError && await timer.WaitForNextTickAsync(limit.Token))
        {
            // Wait for the refresh, which runs after the save returns.
        }

        await Assert.That(vm.IsError).IsTrue();
        await Assert.That(vm.StatusMessage).StartsWith("Saved settings, but the repository list could not be refreshed");
    }

    /// <summary>Verifies tunnel sign-in reports success, a failing CLI, and a provider with no sign-in step.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AuthorizeProvider_ReportsOutcome()
    {
        var exitCode = 0;
        var runner = new FakeProcessRunner((_, _) => new ProcessResult(exitCode, string.Empty, string.Empty), []);
        await using var services = await AdminServices.CreateAsync(_settingsPath, runner);
        var vm = services.ViewModel;

        vm.TunnelKind = TunnelKind.Cloudflare;
        var ok = await vm.AuthorizeProviderCommand.Execute();
        exitCode = 1;
        var failed = await vm.AuthorizeProviderCommand.Execute();
        var failedMessage = vm.StatusMessage;
        vm.TunnelKind = TunnelKind.Manual;
        var unsupported = await vm.AuthorizeProviderCommand.Execute();

        await Assert.That(ok.Succeeded).IsTrue();
        await Assert.That(failed.Succeeded).IsFalse();
        await Assert.That(failedMessage).Contains("exited with code 1");
        await Assert.That(unsupported.ExitCode).IsEqualTo(-1);
        await Assert.That(vm.IsError).IsTrue();
        await Assert.That(vm.Providers.Count).IsGreaterThan(0);
    }

    /// <summary>Verifies a tunnel with no public address still opens, and settings that cannot be saved stop the tunnel from starting.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartSharing_NoAddressOrBadSettings()
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner(), [new ManualTunnelProvider(), new NoAddressProvider()]);
        var vm = services.ViewModel;

        vm.TunnelKind = TunnelKind.Ngrok;
        var open = await vm.StartSharingCommand.Execute();
        vm.PublicBaseUrl = "ftp://bad.example.com";
        var refused = await vm.StartSharingCommand.Execute();

        await Assert.That(open.IsOpen).IsTrue();
        await Assert.That(open.PublicUri).IsNull();
        await Assert.That(refused).IsEqualTo(open);
        await Assert.That(vm.StatusMessage).StartsWith("Tunnel start failed");
    }

    /// <summary>Verifies one invite can be revoked, an unknown one is reported, and revoking all clears the link.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Invites_RevokeOneAndAll()
    {
        await using var services = await AdminServices.CreateAsync(_settingsPath, new FakeProcessRunner());
        var vm = services.ViewModel;
        _ = await vm.MintInviteCommand.Execute();
        _ = await vm.MintInviteCommand.Execute();

        var removed = await vm.RevokeInviteCommand.Execute(vm.Invites[0].Id);
        var unknown = await vm.RevokeInviteCommand.Execute("inv-unknown");
        _ = await vm.RevokeAllInvitesCommand.Execute();

        await Assert.That(removed).IsTrue();
        await Assert.That(unknown).IsFalse();
        await Assert.That(vm.Invites.Count).IsEqualTo(0);
        await Assert.That(vm.LatestInviteUrl).IsNull();
        await Assert.That(services.Audited.Exists(static e => e.Action == "invite.revoke" && e.Outcome == AuditOutcomes.Failure)).IsTrue();
    }

    /// <summary>Verifies the tunnel log and audit list keep only the newest entries, and disposing twice is safe.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Logs_KeepNewestEntries()
    {
        var runner = new FakeProcessRunner(
            static (_, observer) =>
            {
                for (var i = 0; i <= MaxTunnelLogLines; i++)
                {
                    observer?.OnNext($"line {i}");
                }

                return new(0, string.Empty, string.Empty);
            },
            []);
        await using var services = await AdminServices.CreateAsync(_settingsPath, runner);
        var vm = services.ViewModel;
        for (var i = 0; i <= MaxAuditEntries; i++)
        {
            _ = services.AuditLog.Record("test", $"event {i}", AuditOutcomes.Info, "owner", null, null, null);
        }

        vm.TunnelKind = TunnelKind.Cloudflare;
        _ = await vm.AuthorizeProviderCommand.Execute();

        await Assert.That(vm.TunnelLogLines.Count).IsEqualTo(MaxTunnelLogLines);
        await Assert.That(vm.TunnelLogLines[^1]).IsEqualTo($"line {MaxTunnelLogLines}");
        await Assert.That(vm.AuditEntries.Count).IsEqualTo(MaxAuditEntries);
        vm.Dispose();
        vm.Dispose();
    }

    /// <summary>Counts the finished steps.</summary>
    /// <param name="steps">Setup steps.</param>
    /// <returns>Number of steps that are done.</returns>
    private static int CountDone(IReadOnlyList<SetupStep> steps)
    {
        var done = 0;
        foreach (var step in steps)
        {
            done += step.IsDone ? 1 : 0;
        }

        return done;
    }

    /// <summary>Services an <see cref="AdminViewModel"/> needs, owned and disposed together.</summary>
    [DebuggerDisplay("AdminServices")]
    private sealed class AdminServices : IAsyncDisposable
    {
        /// <summary>Settings store.</summary>
        private readonly ReviewerSettingsStore _store;

        /// <summary>HTTP stub.</summary>
        private readonly StubHttpMessageHandler _handler;

        /// <summary>HTTP client.</summary>
        private readonly HttpClient _httpClient;

        /// <summary>Repository index.</summary>
        private readonly RepositoryIndex _index;

        /// <summary>Review dispatcher.</summary>
        private readonly PullRequestReviewDispatcher _dispatcher;

        /// <summary>Invite gate.</summary>
        private readonly InviteGate _inviteGate;

        /// <summary>Audit subscription.</summary>
        private readonly IDisposable _auditSubscription;

        /// <summary>Initializes a new instance of the <see cref="AdminServices"/> class.</summary>
        /// <param name="settingsPath">Settings file.</param>
        /// <param name="runner">Process runner.</param>
        /// <param name="providers">Tunnel providers, or <see langword="null"/> for the built-in ones.</param>
        private AdminServices(string settingsPath, IProcessRunner runner, IEnumerable<ITunnelProvider>? providers)
        {
            _store = new(ReviewerSettings.Default, settingsPath);
            _handler = new(_ => (GitHubStatus, "[]"));
            (var api, _httpClient) = GitHubClientHelpers.CreateClient(_handler, static _ => ValueTask.FromResult(string.Empty));
            _index = new(api, _store, runner);
            _dispatcher = new(_store, runner);
            _inviteGate = new();
            AuditLog = new(TimeProvider.System);
            _auditSubscription = AuditLog.Entries.Subscribe(Audited.Add);
            TunnelHost = new(_store, runner, providers);
            ViewModel = AdminViewModel.Create(_store, _index, _dispatcher, TunnelHost, _inviteGate, AuditLog);
        }

        /// <summary>Gets the view model under test.</summary>
        public AdminViewModel ViewModel { get; }

        /// <summary>Gets or sets the status every GitHub API call answers with.</summary>
        public HttpStatusCode GitHubStatus { get; set; } = HttpStatusCode.OK;

        /// <summary>Gets the tunnel host.</summary>
        public TunnelHost TunnelHost { get; }

        /// <summary>Gets the audit log.</summary>
        public SecurityAuditLog AuditLog { get; }

        /// <summary>Gets the recorded audit entries.</summary>
        public List<AuditEntry> Audited { get; } = [];

        /// <summary>Creates the services with the built-in tunnel providers.</summary>
        /// <param name="settingsPath">Settings file.</param>
        /// <param name="runner">Process runner.</param>
        /// <returns>Services.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Task<AdminServices> CreateAsync(string settingsPath, IProcessRunner runner) => CreateAsync(settingsPath, runner, providers: null);

        /// <summary>Creates the services.</summary>
        /// <param name="settingsPath">Settings file.</param>
        /// <param name="runner">Process runner.</param>
        /// <param name="providers">Tunnel providers, or <see langword="null"/> for the built-in ones.</param>
        /// <returns>Services.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Task<AdminServices> CreateAsync(string settingsPath, IProcessRunner runner, IEnumerable<ITunnelProvider>? providers) =>
            Task.FromResult(new AdminServices(settingsPath, runner, providers));

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            await TunnelHost.DisposeAsync();
            _auditSubscription.Dispose();
            AuditLog.Dispose();
            _inviteGate.Dispose();
            _dispatcher.Dispose();
            _index.Dispose();
            _httpClient.Dispose();
            _handler.Dispose();
            _store.Dispose();
        }
    }

    /// <summary>A tunnel provider whose session has no public address.</summary>
    [DebuggerDisplay("NoAddressProvider")]
    private sealed class NoAddressProvider : ITunnelProvider
    {
        /// <summary>Milliseconds to wait for an address that never comes.</summary>
        private const int WaitMilliseconds = 200;

        /// <inheritdoc />
        public TunnelKind Kind => TunnelKind.Ngrok;

        /// <inheritdoc />
        public string DisplayName => "No address";

        /// <inheritdoc />
        public bool SupportsPersistentUrl => false;

        /// <inheritdoc />
        public bool RequiresAccount => false;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsInstalled(TunnelSettings settings) => true;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings) => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<ITunnelSession> StartAsync(Uri localOrigin, TunnelSettings settings, CancellationToken cancellationToken) =>
            TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.Ngrok, new FakeProcessRunner(), new("ngrok", []), knownPublicUri: null, TimeSpan.FromMilliseconds(WaitMilliseconds), cancellationToken);
    }
}
