// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Components.Shared;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for <see cref="AdminPanelView"/> and the sections it contains.</summary>
[DebuggerDisplay("AdminPanelViewTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class AdminPanelViewTests
{
    /// <summary>Repository added and removed in the scope test.</summary>
    private const string Repository = "dotnet/runtime";

    /// <summary>Organisation added in the scope and setup guide tests.</summary>
    private const string Owner = "dotnet";

    /// <summary>Field for a new organisation.</summary>
    private const string NewOwnerInput = "#new-owner";

    /// <summary>Field for the agent program path.</summary>
    private const string AgentExecutableInput = "#agent-exe";

    /// <summary>Setup guide step that is done.</summary>
    private const string DoneStep = ".setup-step-done";

    /// <summary>Steps in the setup guide.</summary>
    private const int SetupStepCount = 5;

    /// <summary>Optional steps at the end of the setup guide.</summary>
    private const int OptionalStepCount = 2;

    /// <summary>Steps done once the scope is saved.</summary>
    private const int ScopeStepsDone = 1;

    /// <summary>Steps done once the agent is found.</summary>
    private const int AgentStepsDone = 2;

    /// <summary>Steps done once the sandbox is on.</summary>
    private const int SandboxStepsDone = 3;

    /// <summary>Extra options text field.</summary>
    private const string ExtraOptionsInput = "#agent-args";

    /// <summary>Checkboxes for the offered agent options.</summary>
    private const string MoreOptionBox = ".agent-more-options input[type=checkbox]";

    /// <summary>Attribute holding an input's text.</summary>
    private const string ValueAttribute = "value";

    /// <summary>Tunnel provider list.</summary>
    private const string TunnelKindSelect = "#tunnel-kind";

    /// <summary>Days an invite lasts in the invite test.</summary>
    private const int InviteDays = 3;

    /// <summary>Public address used for the manual tunnel.</summary>
    private const string PublicUrl = "https://reviews.example.com";

    /// <summary>Walks a new owner through the setup guide: each step links to its section, and doing what its hint says ticks it off.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SetupGuide_NewOwnerFollowsEachStep_StepsTickOff(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();

        // The shared harness seeds one organisation, and this machine may have the agent installed; undo both so
        // the guide starts where a brand-new owner's would.
        await cut.Find("button[aria-label='Remove reactiveui']").ClickAsync(new());
        await cut.ChangeAsync(AgentExecutableInput, Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"));

        var links = cut.FindAll(".setup-step-link");
        await Assert.That(links.Count).IsEqualTo(SetupStepCount);
        foreach (var link in links)
        {
            var anchor = link.GetAttribute("href")!.Split('#')[1];
            await Assert.That(cut.FindAll($"#{anchor}").Count).IsEqualTo(1).Because($"step link {anchor} must lead to a section");
        }

        await Assert.That(cut.FindAll(DoneStep).Count).IsEqualTo(0);
        await Assert.That(cut.Find(".setup-step-hint").TextContent).IsEqualTo("Add an organisation or a repository, then save.");

        await cut.ChangeAsync(NewOwnerInput, Owner);
        await cut.ClickButtonAsync("Add");
        await cut.ClickButtonAsync("Save");
        await cut.WaitForStateAsync(() => cut.FindAll(DoneStep).Count == ScopeStepsDone);
        await Assert.That(cut.Find(".setup-step-done .setup-step-hint").TextContent).StartsWith("Done.");

        await cut.ChangeAsync(AgentExecutableInput, Environment.ProcessPath!);
        await cut.WaitForStateAsync(() => cut.FindAll(DoneStep).Count == AgentStepsDone);

        await cut.ChangeAsync("#section-sandbox input[type=checkbox]", true);
        await cut.ChangeAsync("#ctr-engine", Environment.ProcessPath!);
        await cut.WaitForStateAsync(() => cut.FindAll(DoneStep).Count == SandboxStepsDone);
        await Assert.That(cut.Markup).Contains("Each review runs in a fresh, locked-down container.");

        var optional = cut.FindAll(".setup-step:not(.setup-step-done) .setup-step-optional");
        await Assert.That(optional.Count).IsEqualTo(OptionalStepCount).Because("only the optional sharing steps are left");
    }

    /// <summary>Verifies ticking an offered agent option adds it to Extra options, and unticking takes only that option out.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AgentMoreOptions_TickAndUntick_EditsExtraOptions(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();
        await cut.ChangeAsync("#agent-kind", nameof(AgentKind.Codex));
        await cut.ChangeAsync(ExtraOptionsInput, "--image=diagram.png");

        await Assert.That(cut.FindAll(MoreOptionBox).Count).IsEqualTo(AgentExtraOptionCatalog.For(AgentKind.Codex).Count);
        await cut.ChangeAsync(MoreOptionBox, true);
        await Assert.That(cut.Find(ExtraOptionsInput).GetAttribute(ValueAttribute)).IsEqualTo("--image=diagram.png --skip-git-repo-check");
        await Assert.That(cut.Find(MoreOptionBox).HasAttribute("checked")).IsTrue();

        await cut.ChangeAsync(MoreOptionBox, false);
        await Assert.That(cut.Find(ExtraOptionsInput).GetAttribute(ValueAttribute)).IsEqualTo("--image=diagram.png");
    }

    /// <summary>Verifies owners, repositories and local folders can be added and removed, bad entries show an error, and saving reports the file.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Scope_AddRemoveAndSave(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();

        await cut.ChangeAsync(NewOwnerInput, "bad owner!");
        await cut.ClickButtonAsync("Add");
        await Assert.That(cut.Find("[role=status]").TextContent).Contains("letters, digits and hyphens");

        await cut.ChangeAsync(NewOwnerInput, Owner);
        await cut.ClickButtonAsync("Add");
        await cut.ChangeAsync("#new-repo", Repository);
        await cut.Find("#new-repo + button").ClickAsync(new());
        await cut.ChangeAsync("#loc-target", Owner);
        await cut.ChangeAsync("input[aria-label='Folder']", Path.GetTempPath());
        await cut.ClickButtonAsync("Map");
        await cut.ChangeAsync("#section-scope input[type=checkbox]", true);
        await cut.ChangeAsync("#gh-token", "tok");
        await Assert.That(cut.Markup).Contains(Repository);
        await Assert.That(cut.Find("button[aria-label='Remove dotnet']")).IsNotNull();

        await cut.Find("button[aria-label='Remove dotnet']").ClickAsync(new());
        await cut.Find("button[aria-label='Remove dotnet/runtime']").ClickAsync(new());
        await cut.ClickButtonAsync("Remove");
        await Assert.That(cut.Markup.Contains(Repository, StringComparison.Ordinal)).IsFalse();

        await cut.ClickButtonAsync("Save");
        await cut.WaitForStateAsync(() => cut.Markup.Contains("Saved settings to", StringComparison.Ordinal));
    }

    /// <summary>Verifies each coding agent shows its own options and the install badge follows the chosen program or container engine.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Agent_OptionsAndInstallBadge(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();

        foreach (var kind in new[] { AgentKind.Codex, AgentKind.Antigravity, AgentKind.ClaudeCode })
        {
            await cut.ChangeAsync("#agent-kind", kind.ToString());
        }

        await cut.ChangeAsync(AgentExecutableInput, Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"));
        await cut.WaitForStateAsync(() => cut.Markup.Contains("Not found", StringComparison.Ordinal));

        await cut.ChangeAsync(AgentExecutableInput, Environment.ProcessPath!);
        await cut.WaitForStateAsync(() => cut.Markup.Contains(">Installed<", StringComparison.Ordinal));

        await cut.ChangeAsync("#section-sandbox input[type=checkbox]", true);
        await cut.ChangeAsync("#ctr-engine", Environment.ProcessPath!);
        await cut.WaitForStateAsync(() => cut.Markup.Contains("Container CLI found", StringComparison.Ordinal));
        await Assert.That(cut.Markup).Contains("Container per review");

        await cut.ClickButtonAsync("Save agent");
        await cut.ClickButtonAsync("Save sandbox");
    }

    /// <summary>Verifies each tunnel provider shows its own settings, and a manual tunnel opens and closes.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Sharing_SwitchProvidersAndOpenManualTunnel(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();

        await cut.ChangeAsync(TunnelKindSelect, TunnelKind.Ngrok.ToString());
        await cut.ClickButtonAsync("Sign in to provider");
        await cut.ChangeAsync(TunnelKindSelect, TunnelKind.DevTunnel.ToString());
        await cut.ChangeAsync("#devtunnel-mode", DevTunnelAuthMode.OrganizationOAuth.ToString());
        await cut.ChangeAsync("#devtunnel-org", "contoso");
        await Assert.That(cut.Find("#devtunnel-org")).IsNotNull();

        await cut.ChangeAsync(TunnelKindSelect, TunnelKind.Manual.ToString());
        await cut.ChangeAsync("#manual-url", PublicUrl);
        await cut.ClickButtonAsync("Open tunnel");
        await cut.WaitForStateAsync(() => harness.App.AuditEntries.Exists(static e => e.Action == "tunnel.start"));

        await cut.ClickButtonAsync("Close tunnel");
        await cut.WaitForStateAsync(() => harness.App.AuditEntries.Exists(static e => e.Action == "tunnel.stop"));
    }

    /// <summary>Verifies an invite link is created and shown, one invite can be revoked, and all can be revoked at once.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Invites_CreateAndRevoke(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = harness.Context.Render<AdminPanelView>();
        await cut.ChangeAsync(TunnelKindSelect, TunnelKind.Manual.ToString());
        await cut.ChangeAsync("#manual-url", PublicUrl);
        await cut.ClickButtonAsync("Save");

        await cut.ChangeAsync("#invite-label", "bob");
        await cut.ChangeAsync("#invite-days", InviteDays);
        await cut.ClickButtonAsync("Create invite link");
        await Assert.That(cut.Find("#invite-url").GetAttribute(ValueAttribute)).StartsWith(PublicUrl);

        await cut.ClickButtonAsync("Revoke");
        await Assert.That(harness.App.InviteGate.CurrentInvites.Count).IsEqualTo(0);

        await cut.ClickButtonAsync("Create invite link");
        await cut.ClickButtonAsync("Revoke all");
        await Assert.That(harness.App.InviteGate.CurrentInvites.Count).IsEqualTo(0);
    }

    /// <summary>Verifies the audit log colours each outcome.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Audit_ColoursOutcomes(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        foreach (var outcome in new[] { AuditOutcomes.Success, AuditOutcomes.Denied, AuditOutcomes.Failure, AuditOutcomes.Info })
        {
            _ = harness.App.AuditLog.Record("test", "check", outcome, "owner", source: null, target: null, detail: null);
        }

        var cut = harness.Context.Render<AdminPanelView>();

        await Assert.That(cut.FindAll("#section-audit .badge-live").Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(cut.FindAll("#section-audit .badge-error").Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(cut.FindAll("#section-audit .badge-warn").Count).IsGreaterThanOrEqualTo(1);
    }
}
