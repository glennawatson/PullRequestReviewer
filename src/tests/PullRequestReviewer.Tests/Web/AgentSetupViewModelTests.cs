// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="AgentSetupViewModel"/>.</summary>
[DebuggerDisplay("AgentSetupViewModelTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class AgentSetupViewModelTests
{
    /// <summary>Network the allow-list preset uses.</summary>
    private const string AllowListNetwork = "prr-agents";

    /// <summary>Proxy the allow-list preset uses.</summary>
    private const string AllowListProxy = "http://prr-egress:3128";

    /// <summary>Spending limit in the saved settings.</summary>
    private const decimal Budget = 2M;

    /// <summary>CPU limit in the saved settings.</summary>
    private const double TwoCpus = 2;

    /// <summary>A time limit above the allowed maximum.</summary>
    private const int TooManyMinutes = 100_000;

    /// <summary>A proxy the owner typed in.</summary>
    private const string OwnProxy = "http://proxy.internal:3128";

    /// <summary>Verifies each agent kind creates its own agent.</summary>
    /// <param name="kind">Agent kind.</param>
    /// <param name="expected">Expected agent type name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, nameof(ClaudeCodeAgent))]
    [Arguments(AgentKind.Codex, nameof(CodexAgent))]
    [Arguments(AgentKind.Antigravity, nameof(AntigravityAgent))]
    public async Task CreateAgent_ForEachKind(AgentKind kind, string expected) =>
        await Assert.That(AgentSetupViewModel.CreateAgent(kind).GetType().Name).IsEqualTo(expected);

    /// <summary>Verifies saved settings load back unchanged, and only options the chosen agent supports are saved.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAndBuild_KeepsOnlySupportedOptions()
    {
        var saved = AgentSettings.Default with
        {
            Kind = AgentKind.ClaudeCode,
            Model = "opus",
            FallbackModel = "sonnet",
            MaxBudgetUsd = Budget,
            LocalModelProvider = "ollama",
            ExtraArguments = ["--verbose"],
            Container = AgentContainerSettings.Default with { Enabled = true, Runtime = "runsc", Cpus = TwoCpus },
        };
        var vm = new AgentSetupViewModel();

        vm.Load(saved);
        var claude = vm.Build();
        vm.Kind = AgentKind.Codex;
        var codex = vm.Build();
        vm.Engine = " ";
        vm.Image = string.Empty;
        vm.TimeoutMinutes = 0;
        var defaults = vm.Build();

        await Assert.That(claude.FallbackModel).IsEqualTo("sonnet");
        await Assert.That(claude.MaxBudgetUsd).IsEqualTo(Budget);
        await Assert.That(claude.LocalModelProvider).IsNull();
        await Assert.That(claude.ExtraArguments).IsEquivalentTo(["--verbose"]);
        await Assert.That(claude.Container!.Runtime).IsEqualTo("runsc");
        await Assert.That(codex.FallbackModel).IsNull();
        await Assert.That(codex.MaxBudgetUsd).IsNull();
        await Assert.That(codex.LocalModelProvider).IsEqualTo("ollama");
        await Assert.That(defaults.Container!.Engine).IsEqualTo(AgentContainerSettings.Default.Engine);
        await Assert.That(defaults.Container.Image).IsEqualTo(AgentContainerSettings.Default.Image);
        await Assert.That(defaults.TimeoutMinutes).IsEqualTo(1);
        await Assert.That(vm.LocalModelProviders).IsEquivalentTo(AgentOptionValues.SupportedLocalModelProviders);
    }

    /// <summary>Verifies loaded settings pick the matching network choice.</summary>
    /// <param name="network">Saved network.</param>
    /// <param name="proxy">Saved proxy.</param>
    /// <param name="expected">Expected choice.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, null, SandboxNetworkMode.FullInternet)]
    [Arguments(null, OwnProxy, SandboxNetworkMode.Custom)]
    [Arguments("NONE", null, SandboxNetworkMode.None)]
    [Arguments("none", OwnProxy, SandboxNetworkMode.Custom)]
    [Arguments(AllowListNetwork, AllowListProxy, SandboxNetworkMode.AllowList)]
    [Arguments(AllowListNetwork, null, SandboxNetworkMode.Custom)]
    [Arguments(AllowListNetwork, OwnProxy, SandboxNetworkMode.Custom)]
    [Arguments("my-net", AllowListProxy, SandboxNetworkMode.Custom)]
    public async Task Load_PicksNetworkChoice(string? network, string? proxy, SandboxNetworkMode expected)
    {
        var vm = new AgentSetupViewModel();

        vm.Load(AgentSettings.Default with { Container = AgentContainerSettings.Default with { Network = network, HttpsProxy = proxy } });

        await Assert.That(vm.NetworkMode).IsEqualTo(expected);
    }

    /// <summary>Verifies each network choice fills in the network and proxy, and Custom keeps what was typed.</summary>
    /// <param name="mode">Network choice.</param>
    /// <param name="network">Expected network.</param>
    /// <param name="proxy">Expected proxy.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(SandboxNetworkMode.AllowList, AllowListNetwork, AllowListProxy)]
    [Arguments(SandboxNetworkMode.None, "none", "")]
    [Arguments(SandboxNetworkMode.Custom, "typed", OwnProxy)]
    [Arguments(SandboxNetworkMode.FullInternet, "", "")]
    public async Task NetworkMode_AppliesPreset(SandboxNetworkMode mode, string network, string proxy)
    {
        var vm = new AgentSetupViewModel { Network = "typed", Proxy = OwnProxy };
        if (mode == SandboxNetworkMode.FullInternet)
        {
            vm.NetworkMode = SandboxNetworkMode.None;
        }

        vm.NetworkMode = mode;

        await Assert.That(vm.Network).IsEqualTo(network);
        await Assert.That(vm.Proxy).IsEqualTo(proxy);
    }

    /// <summary>Verifies the preview shows the agent command on this machine or the container command, quoting text with spaces.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildCommandPreview_HostAndContainer()
    {
        var vm = new AgentSetupViewModel();
        var host = vm.BuildCommandPreview();
        vm.ContainerEnabled = true;
        var container = vm.BuildCommandPreview();

        await Assert.That(host!).StartsWith("claude ");
        await Assert.That(host!).Contains("'<review prompt>'");
        await Assert.That(container!).StartsWith("docker run ");
        await Assert.That(container!).Contains("/workspace");
        await Assert.That(vm.DescribeProblem()).IsNull();
    }

    /// <summary>Verifies a setting that cannot build a command gives no preview and a reason, and a setting outside its range gives a reason.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_ReportsInvalidSettings()
    {
        var badImage = new AgentSetupViewModel { ContainerEnabled = true, Image = "bad image!" };
        var tooLong = new AgentSetupViewModel { TimeoutMinutes = TooManyMinutes };

        await Assert.That(badImage.BuildCommandPreview()).IsNull();
        await Assert.That(badImage.DescribeProblem()).IsNotNull();
        await Assert.That(tooLong.BuildCommandPreview()).IsNotNull();
        await Assert.That(tooLong.DescribeProblem()).IsNotNull();
    }
}
