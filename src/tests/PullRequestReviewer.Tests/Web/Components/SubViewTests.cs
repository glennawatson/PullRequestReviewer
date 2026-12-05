// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Components.Shared;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for sub-views that take a view model: <see cref="SandboxSettingsView"/>, <see cref="OwnerFilterStrip"/>, <see cref="SelectedRepositoryPullsSubView"/>, studio status.</summary>
[DebuggerDisplay("SubViewTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class SubViewTests
{
    /// <summary>Hint shown for an unknown runtime.</summary>
    private const string CustomRuntimeHint = "A custom runtime registered with your container engine.";

    /// <summary>Verifies each container runtime explains what it isolates, and an unknown runtime is offered as a custom choice.</summary>
    /// <param name="runtime">Runtime name typed in.</param>
    /// <param name="hint">Start of the hint shown.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "Shares this machine's kernel")]
    [Arguments("runsc", "Runs the agent on gVisor")]
    [Arguments("krun", "Runs the container in a tiny virtual machine")]
    [Arguments("kata", "Runs the container in a lightweight virtual machine")]
    [Arguments("io.example.runtime", CustomRuntimeHint)]
    public async Task SandboxSettings_RuntimeHints(string runtime, string hint, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = RenderSandbox(harness);

        await cut.ChangeAsync("#ctr-runtime-name", runtime);

        await Assert.That(cut.Markup).Contains(hint);
        await Assert.That(cut.Markup.Contains("(custom)", StringComparison.Ordinal)).IsEqualTo(hint == CustomRuntimeHint);
    }

    /// <summary>Verifies each network choice explains what the agent can reach, and only the custom choice asks for a network and proxy.</summary>
    /// <param name="mode">Network choice.</param>
    /// <param name="hint">Start of the hint shown.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(SandboxNetworkMode.AllowList, "Uses the prr-agents network")]
    [Arguments(SandboxNetworkMode.FullInternet, "The agent can reach any site")]
    [Arguments(SandboxNetworkMode.None, "No network at all")]
    [Arguments(SandboxNetworkMode.Custom, "Use a network and proxy you set up yourself")]
    public async Task SandboxSettings_NetworkHints(SandboxNetworkMode mode, string hint, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var cut = RenderSandbox(harness);

        await cut.ChangeAsync("#ctr-network-mode", mode.ToString());

        await Assert.That(cut.Markup).Contains(hint);
        await Assert.That(cut.FindAll("#ctr-proxy").Count).IsEqualTo(mode == SandboxNetworkMode.Custom ? 1 : 0);
    }

    /// <summary>Verifies the owner filter is empty without a view model, and with no owners only the owner is told to add one.</summary>
    /// <param name="isLocalOwner">Whether the owner is viewing.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task OwnerFilterStrip_NoOwners_HintsOnlyForOwner(bool isLocalOwner, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var store = harness.Services.GetRequiredService<ReviewerSettingsStore>();
        _ = await store.SaveAsync(store.Current with { AllowedOwners = [] }, cancellationToken);
        var vm = harness.Services.GetRequiredService<ReviewStudioViewModel>();

        var empty = harness.Context.Render<OwnerFilterStrip>(p => p.Add(static x => x.IsLocalOwner, isLocalOwner));
        var cut = harness.Context.Render<OwnerFilterStrip>(p => p.Add(static x => x.ViewModel, vm).Add(static x => x.IsLocalOwner, isLocalOwner));

        await Assert.That(empty.Markup.Trim()).IsEmpty();
        await Assert.That(cut.Markup.Contains("No GitHub owners configured yet", StringComparison.Ordinal)).IsEqualTo(isLocalOwner);
    }

    /// <summary>Verifies the pull request list is empty without a view model.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SelectedRepositoryPulls_NoViewModel_RendersNothing(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);

        var cut = harness.Context.Render<SelectedRepositoryPullsSubView>();

        await Assert.That(cut.Markup.Trim()).IsEmpty();
    }

    /// <summary>Verifies the studio shows "Syncing..." while busy, hides a blank status, and marks errors.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReviewStudio_BusyAndErrorStatus(CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);
        var vm = harness.Services.GetRequiredService<ReviewStudioViewModel>();
        var cut = harness.Context.Render<ReviewStudioView>(static p => p.Add(static x => x.Requester, ReviewRequester.Owner));
        await cut.WaitForStateAsync(() => !vm.IsBusy);

        await cut.InvokeAsync(() =>
        {
            vm.IsBusy = true;
            vm.StatusMessage = " ";
        });
        await cut.WaitForStateAsync(() => cut.Markup.Contains("Syncing...", StringComparison.Ordinal));
        await Assert.That(cut.FindAll("[role=status]").Count).IsEqualTo(0);

        await cut.InvokeAsync(() =>
        {
            vm.IsError = true;
            vm.StatusMessage = "GitHub sync failed";
        });
        await cut.WaitForStateAsync(() => cut.FindAll(".banner-error").Count > 0);
    }

    /// <summary>Renders the sandbox settings with the container turned on.</summary>
    /// <param name="harness">Component harness.</param>
    /// <returns>Rendered view.</returns>
    private static IRenderedComponent<SandboxSettingsView> RenderSandbox(ComponentHarness harness)
    {
        var agent = harness.Services.GetRequiredService<AdminViewModel>().Agent;
        agent.ContainerEnabled = true;
        return harness.Context.Render<SandboxSettingsView>(p => p.Add(static x => x.ViewModel, agent));
    }
}
