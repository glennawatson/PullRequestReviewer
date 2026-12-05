// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Web.Models;

namespace PullRequestReviewer.Web.ViewModels;

/// <summary>Editable coding agent and review sandbox settings for Admin, with validation and a preview of the exact command each review runs.</summary>
[DebuggerDisplay("AgentSetupViewModel: {Kind} (Container={ContainerEnabled})")]
public sealed partial class AgentSetupViewModel : ReactiveObject
{
    /// <summary>Network created by <c>docker/egress/compose.yaml</c>.</summary>
    private const string AllowListNetwork = "prr-agents";

    /// <summary>Proxy created by <c>docker/egress/compose.yaml</c>.</summary>
    private const string AllowListProxy = "http://prr-egress:3128";

    /// <summary>Network name that turns networking off in every Docker-compatible engine.</summary>
    private const string NoNetwork = "none";

    /// <summary>Checkout path shown in the command preview.</summary>
    private const string PreviewCheckout = "/path/to/checkout";

    /// <summary>Container name shown in the command preview.</summary>
    private const string PreviewContainerName = "prr-agent-RUN";

    /// <summary>Prompt placeholder shown in the command preview.</summary>
    private const string PreviewPrompt = "<review prompt>";

    /// <summary>Backing field for <see cref="NetworkMode"/>.</summary>
    private SandboxNetworkMode _networkMode;

    /// <summary>Gets or sets the coding agent.</summary>
    [Reactive]
    public partial AgentKind Kind { get; set; } = AgentKind.ClaudeCode;

    /// <summary>Gets or sets the model; blank uses the agent's default.</summary>
    [Reactive]
    public partial string Model { get; set; } = string.Empty;

    /// <summary>Gets or sets how hard the agent thinks.</summary>
    [Reactive]
    public partial ReviewEffort Effort { get; set; }

    /// <summary>Gets or sets the review time limit in minutes.</summary>
    [Reactive]
    public partial int TimeoutMinutes { get; set; } = AgentSettings.DefaultTimeoutMinutes;

    /// <summary>Gets or sets extra review guidance added to every prompt.</summary>
    [Reactive]
    public partial string ReviewInstructions { get; set; } = string.Empty;

    /// <summary>Gets or sets Claude Code's fallback models.</summary>
    [Reactive]
    public partial string FallbackModel { get; set; } = string.Empty;

    /// <summary>Gets or sets Claude Code's spending limit per review in US dollars.</summary>
    [Reactive]
    public partial decimal? MaxBudgetUsd { get; set; }

    /// <summary>Gets or sets Codex's local model provider.</summary>
    [Reactive]
    public partial string LocalModelProvider { get; set; } = string.Empty;

    /// <summary>Gets or sets the agent executable path override used on this machine.</summary>
    [Reactive]
    public partial string ExecutablePath { get; set; } = string.Empty;

    /// <summary>Gets or sets extra command-line options, separated by spaces.</summary>
    [Reactive]
    public partial string ExtraArgumentsText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether each review runs in its own container.</summary>
    [Reactive]
    public partial bool ContainerEnabled { get; set; }

    /// <summary>Gets or sets the container CLI.</summary>
    [Reactive]
    public partial string Engine { get; set; } = AgentContainerSettings.Default.Engine;

    /// <summary>Gets or sets the agent image.</summary>
    [Reactive]
    public partial string Image { get; set; } = AgentContainerSettings.Default.Image;

    /// <summary>Gets or sets the OCI runtime; blank uses the engine's default.</summary>
    [Reactive]
    public partial string Runtime { get; set; } = string.Empty;

    /// <summary>Gets or sets the container network.</summary>
    [Reactive]
    public partial string Network { get; set; } = string.Empty;

    /// <summary>Gets or sets the egress proxy URL.</summary>
    [Reactive]
    public partial string Proxy { get; set; } = string.Empty;

    /// <summary>Gets or sets the sign-in volume.</summary>
    [Reactive]
    public partial string HomeVolume { get; set; } = string.Empty;

    /// <summary>Gets or sets the memory limit in megabytes.</summary>
    [Reactive]
    public partial int MemoryMegabytes { get; set; } = AgentContainerSettings.DefaultMemoryMegabytes;

    /// <summary>Gets or sets the CPU limit; blank leaves CPU unlimited.</summary>
    [Reactive]
    public partial double? Cpus { get; set; }

    /// <summary>Gets or sets the process limit.</summary>
    [Reactive]
    public partial int MaxProcesses { get; set; } = AgentContainerSettings.DefaultMaxProcesses;

    /// <summary>Gets or sets the in-memory <c>/tmp</c> size in megabytes.</summary>
    [Reactive]
    public partial int TmpMegabytes { get; set; } = AgentContainerSettings.DefaultTmpMegabytes;

    /// <summary>Gets or sets when the image is downloaded.</summary>
    [Reactive]
    public partial ContainerPullPolicy PullPolicy { get; set; }

    /// <summary>Gets a value indicating whether the selected agent has fallback models.</summary>
    public bool SupportsFallbackModel => Kind == AgentKind.ClaudeCode;

    /// <summary>Gets a value indicating whether the selected agent has a spending limit.</summary>
    public bool SupportsBudget => Kind == AgentKind.ClaudeCode;

    /// <summary>Gets a value indicating whether the selected agent can use a local model.</summary>
    public bool SupportsLocalModels => Kind == AgentKind.Codex;

    /// <summary>Gets the optional options offered as choices for the selected agent.</summary>
    public IReadOnlyList<AgentExtraOption> AvailableOptions => AgentExtraOptionCatalog.For(Kind);

    /// <summary>Gets the local model providers the selected agent supports.</summary>
    public IReadOnlyList<string> LocalModelProviders => AgentOptionValues.SupportedLocalModelProviders;

    /// <summary>Gets or sets the network choice; a preset fills in the network and proxy, and Custom keeps what the owner typed.</summary>
    public SandboxNetworkMode NetworkMode
    {
        get => _networkMode;
        set
        {
            _ = this.RaiseAndSetIfChanged(ref _networkMode, value);
            ApplyNetworkPreset(value);
        }
    }

    /// <summary>Creates the agent for <paramref name="kind"/>.</summary>
    /// <param name="kind">Agent family.</param>
    /// <returns>The agent.</returns>
    public static ICodingAgent CreateAgent(AgentKind kind) => kind switch
    {
        AgentKind.Codex => new CodexAgent(),
        AgentKind.Antigravity => new AntigravityAgent(),
        _ => new ClaudeCodeAgent(),
    };

    /// <summary>Fills the form from saved settings.</summary>
    /// <param name="agent">Saved agent settings.</param>
    public void Load(AgentSettings agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        Kind = agent.Kind;
        Model = agent.Model ?? string.Empty;
        Effort = agent.Effort;
        TimeoutMinutes = agent.TimeoutMinutes;
        ReviewInstructions = agent.ReviewInstructions ?? string.Empty;
        FallbackModel = agent.FallbackModel ?? string.Empty;
        MaxBudgetUsd = agent.MaxBudgetUsd;
        LocalModelProvider = agent.LocalModelProvider ?? string.Empty;
        ExecutablePath = agent.ExecutablePath ?? string.Empty;
        ExtraArgumentsText = string.Join(' ', agent.ExtraArguments);
        LoadContainer(agent.Container ?? AgentContainerSettings.Default);
    }

    /// <summary>Builds agent settings from the form. Options for other agents are dropped so only what the selected agent uses is saved.</summary>
    /// <returns>Agent settings.</returns>
    public AgentSettings Build() =>
        new(
            Kind,
            NullIfBlank(ExecutablePath),
            NullIfBlank(Model),
            SplitArguments(ExtraArgumentsText),
            Math.Max(1, TimeoutMinutes),
            BuildContainer(),
            Effort,
            SupportsFallbackModel ? NullIfBlank(FallbackModel) : null,
            SupportsBudget ? MaxBudgetUsd : null,
            NullIfBlank(ReviewInstructions),
            SupportsLocalModels ? NullIfBlank(LocalModelProvider) : null);

    /// <summary>Checks whether <paramref name="option"/> is in the extra options.</summary>
    /// <param name="option">Offered option.</param>
    /// <returns><see langword="true"/> when the option is set.</returns>
    public bool IsOptionOn(AgentExtraOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return Array.Exists(SplitArguments(ExtraArgumentsText), option.Matches);
    }

    /// <summary>Adds <paramref name="option"/> to the extra options, or removes it when <paramref name="on"/> is <see langword="false"/>.</summary>
    /// <param name="option">Offered option.</param>
    /// <param name="on">Whether the option should be set.</param>
    public void SetOption(AgentExtraOption option, bool on)
    {
        ArgumentNullException.ThrowIfNull(option);
        var kept = Array.FindAll(SplitArguments(ExtraArgumentsText), argument => !option.Matches(argument));
        ExtraArgumentsText = string.Join(' ', on ? [.. kept, option.Argument] : kept);
    }

    /// <summary>Checks the form and describes the first problem in plain words.</summary>
    /// <returns>The problem, or <see langword="null"/> when the settings are ready to use.</returns>
    public string? DescribeProblem()
    {
        try
        {
            _ = BuildCommand();
            return ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { Agent = Build() });
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Builds the command a review would run, with placeholders for the checkout, run ID and prompt.</summary>
    /// <returns>The command line, or <see langword="null"/> when the settings have a problem.</returns>
    public string? BuildCommandPreview()
    {
        try
        {
            return FormatCommand(BuildCommand());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Normalizes blank strings to <see langword="null"/>.</summary>
    /// <param name="value">Input string.</param>
    /// <returns>Trimmed string or <see langword="null"/>.</returns>
    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Splits space-separated options.</summary>
    /// <param name="raw">Options text.</param>
    /// <returns>Options.</returns>
    private static string[] SplitArguments(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? [] : raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Works out which network choice matches <paramref name="network"/> and <paramref name="proxy"/>.</summary>
    /// <param name="network">Network name.</param>
    /// <param name="proxy">Proxy URL.</param>
    /// <returns>The matching choice.</returns>
    private static SandboxNetworkMode DescribeNetworkMode(string? network, string? proxy)
    {
        var hasProxy = !string.IsNullOrWhiteSpace(proxy);
        if (string.IsNullOrWhiteSpace(network))
        {
            return hasProxy ? SandboxNetworkMode.Custom : SandboxNetworkMode.FullInternet;
        }

        var name = network.Trim();
        if (!hasProxy && string.Equals(name, NoNetwork, StringComparison.OrdinalIgnoreCase))
        {
            return SandboxNetworkMode.None;
        }

        return string.Equals(name, AllowListNetwork, StringComparison.Ordinal) && string.Equals(proxy?.Trim(), AllowListProxy, StringComparison.Ordinal)
            ? SandboxNetworkMode.AllowList
            : SandboxNetworkMode.Custom;
    }

    /// <summary>Formats a process as one shell-style line, quoting arguments with spaces or quotes.</summary>
    /// <param name="spec">Process.</param>
    /// <returns>Command line.</returns>
    private static string FormatCommand(ProcessSpec spec)
    {
        var builder = new StringBuilder(spec.FileName);
        foreach (var argument in spec.Arguments)
        {
            _ = builder.Append(' ');
            _ = argument.Length > 0 && argument.AsSpan().IndexOfAny(" \"'") < 0
                ? builder.Append(argument)
                : builder.Append('\'').Append(argument.Replace("'", "'\\''", StringComparison.Ordinal)).Append('\'');
        }

        return builder.ToString();
    }

    /// <summary>Fills the container fields.</summary>
    /// <param name="container">Saved container settings.</param>
    private void LoadContainer(AgentContainerSettings container)
    {
        ContainerEnabled = container.Enabled;
        Engine = container.Engine;
        Image = container.Image;
        Runtime = container.Runtime ?? string.Empty;
        Network = container.Network ?? string.Empty;
        Proxy = container.HttpsProxy ?? string.Empty;
        HomeVolume = container.HomeVolume ?? string.Empty;
        MemoryMegabytes = container.MemoryMegabytes;
        Cpus = container.Cpus;
        MaxProcesses = container.MaxProcesses;
        TmpMegabytes = container.TmpMegabytes;
        PullPolicy = container.PullPolicy;
        _networkMode = DescribeNetworkMode(container.Network, container.HttpsProxy);
        this.RaisePropertyChanged(nameof(NetworkMode));
    }

    /// <summary>Fills in the network and proxy for a preset choice.</summary>
    /// <param name="mode">Network choice.</param>
    private void ApplyNetworkPreset(SandboxNetworkMode mode)
    {
        switch (mode)
        {
            case SandboxNetworkMode.FullInternet:
                {
                    Network = string.Empty;
                    Proxy = string.Empty;
                    break;
                }

            case SandboxNetworkMode.AllowList:
                {
                    Network = AllowListNetwork;
                    Proxy = AllowListProxy;
                    break;
                }

            case SandboxNetworkMode.None:
                {
                    Network = NoNetwork;
                    Proxy = string.Empty;
                    break;
                }

            default:
                {
                    // Custom keeps whatever the owner typed into the network and proxy fields.
                    break;
                }
        }
    }

    /// <summary>Builds container settings from the form.</summary>
    /// <returns>Container settings.</returns>
    private AgentContainerSettings BuildContainer() =>
        new(
            ContainerEnabled,
            NullIfBlank(Engine) ?? AgentContainerSettings.Default.Engine,
            NullIfBlank(Image) ?? AgentContainerSettings.Default.Image,
            NullIfBlank(Network),
            NullIfBlank(Proxy),
            NullIfBlank(HomeVolume),
            MemoryMegabytes,
            MaxProcesses,
            NullIfBlank(Runtime),
            Cpus,
            TmpMegabytes,
            PullPolicy);

    /// <summary>Builds the agent process, wrapped in the container run when the sandbox is on.</summary>
    /// <returns>The process a review would start.</returns>
    /// <exception cref="ArgumentException">Thrown when a setting is not valid.</exception>
    private ProcessSpec BuildCommand()
    {
        var settings = Build();
        var inContainer = settings.RunsInContainer;
        var request = new AgentReviewRequest(
            inContainer ? AgentContainerCommand.WorkspacePath : PreviewCheckout,
            PreviewPrompt,
            inContainer ? AgentContainerCommand.ScratchOutputPath : $"{PreviewCheckout}/review.md",
            inContainer ? settings with { ExecutablePath = null } : settings,
            new Dictionary<string, string?>(StringComparer.Ordinal));
        var agentProcess = CreateAgent(Kind).CreateReviewProcess(request);
        return inContainer
            ? AgentContainerCommand.Build(agentProcess, settings.Container!, PreviewCheckout, PreviewContainerName, new Dictionary<string, string?>(StringComparer.Ordinal))
            : agentProcess;
    }
}
