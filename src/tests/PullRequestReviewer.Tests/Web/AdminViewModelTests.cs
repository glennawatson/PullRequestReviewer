// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="AdminViewModel"/>.</summary>
[DebuggerDisplay("AdminViewModelTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed partial class AdminViewModelTests : IDisposable
{
    /// <summary>Per-test settings file.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-admin-{Guid.NewGuid():N}.json");

    /// <inheritdoc />
    public void Dispose()
    {
        if (File.Exists(_settingsPath))
        {
            File.Delete(_settingsPath);
        }
    }

    /// <summary>Verifies the owner's choices are saved, sharing opens, an invite link carries its token after <c>#</c>, and every step is audited.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Commands_OwnerWorkflow_PersistsSharesMintsAndAudits(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var runner = new FakeProcessRunner(static (_, _) => new ProcessResult(0, string.Empty, string.Empty), ["https://admin-test.trycloudflare.com"]);
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        using var handler = new StubHttpMessageHandler(static _ => (HttpStatusCode.OK, "[]"));
        var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult(string.Empty));
        using var ownedClient = httpClient;
        using var index = new RepositoryIndex(api, store, runner);
        using var dispatcher = new PullRequestReviewDispatcher(store, runner);
        using var inviteGate = new InviteGate();
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        await using var tunnelHost = new TunnelHost(store, runner);
        var audited = new List<AuditEntry>();
        using var auditSubscription = auditLog.Entries.Subscribe(audited.Add);
        using var vm = AdminViewModel.Create(store, index, dispatcher, tunnelHost, inviteGate, auditLog);

        vm.NewOwner = "glennawatson";
        _ = await vm.AddOwnerCommand.Execute();
        vm.NewRepository = "reactiveui/ReactiveUI";
        _ = await vm.AddRepositoryCommand.Execute();
        vm.AllowGuestPrivateRepositories = true;
        var saved = await vm.SaveSettingsCommand.Execute();

        await Assert.That(saved.AllowedOwners).Contains("glennawatson");
        await Assert.That(saved.RepositoryAllowList).Contains("reactiveui/ReactiveUI");
        await Assert.That(saved.AllowGuestPrivateRepositories).IsTrue();
        await Assert.That(saved.ListenPort).IsEqualTo(ReviewerSettings.Default.ListenPort);

        var status = await vm.StartSharingCommand.Execute();
        var url = await vm.MintInviteCommand.Execute();

        await Assert.That(status.IsOpen).IsTrue();
        await Assert.That(url).StartsWith("https://admin-test.trycloudflare.com/invite#prr_");
        await Assert.That(vm.Invites.Count).IsEqualTo(1);
        await Assert.That(audited.Exists(static e => e.Action == "settings.save")).IsTrue();
        await Assert.That(audited.Exists(static e => e.Action == "tunnel.start")).IsTrue();
        await Assert.That(audited.Exists(static e => e.Action == "invite.mint")).IsTrue();
    }

    /// <summary>Verifies names that are not valid GitHub names are refused.</summary>
    /// <param name="owner">Rejected owner text.</param>
    /// <param name="repository">Rejected repository text.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("bad owner", "no-slash")]
    [Arguments("../etc", "a/b/c")]
    [Arguments("owner;rm", "owner/repo name")]
    public async Task AddCommands_InvalidNames_AreRefused(string owner, string repository)
    {
        var runner = new FakeProcessRunner();
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        using var handler = new StubHttpMessageHandler(static _ => (HttpStatusCode.OK, "[]"));
        var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult(string.Empty));
        using var ownedClient = httpClient;
        using var index = new RepositoryIndex(api, store, runner);
        using var dispatcher = new PullRequestReviewDispatcher(store, runner);
        using var inviteGate = new InviteGate();
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        await using var tunnelHost = new TunnelHost(store, runner);
        using var vm = AdminViewModel.Create(store, index, dispatcher, tunnelHost, inviteGate, auditLog);

        vm.NewOwner = owner;
        _ = await vm.AddOwnerCommand.Execute();
        vm.NewRepository = repository;
        _ = await vm.AddRepositoryCommand.Execute();

        await Assert.That(vm.AllowedOwners.Count).IsEqualTo(0);
        await Assert.That(vm.AllowedRepositories.Count).IsEqualTo(0);
        await Assert.That(vm.IsError).IsTrue();
    }
}
