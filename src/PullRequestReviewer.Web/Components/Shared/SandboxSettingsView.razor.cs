// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Review sandbox settings: container, isolation runtime, network, sign-in and limits.</summary>
[DebuggerDisplay("SandboxSettingsView")]
public partial class SandboxSettingsView : ReactiveComponentBase<AgentSetupViewModel>
{
    /// <summary>Runtimes offered in the list, from the engine default to virtual machines with their own kernel.</summary>
    private static readonly RuntimeChoice[] KnownRuntimes =
    [
        new(string.Empty, "Standard container (engine default)"),
        new("runsc", "gVisor (runsc): user-space kernel"),
        new("krun", "libkrun (krun): microVM, Podman"),
        new("kata", "Kata Containers: lightweight VM"),
    ];

    /// <summary>Gets the agent images built from <c>docker/agent.Dockerfile</c>.</summary>
    protected static IReadOnlyList<string> AgentImages { get; } =
    [
        "pull-request-reviewer-agent:dotnet",
        "pull-request-reviewer-agent:node",
        "pull-request-reviewer-agent:python",
        "pull-request-reviewer-agent:go",
        "pull-request-reviewer-agent:rust",
        "pull-request-reviewer-agent:java",
    ];

    /// <summary>Gets the runtimes to list, adding <paramref name="current"/> when it is not one of the known ones.</summary>
    /// <param name="current">Runtime currently set.</param>
    /// <returns>Runtime choices.</returns>
    protected static IReadOnlyList<RuntimeChoice> RuntimeChoices(string current)
    {
        var name = current.Trim();
        foreach (var known in KnownRuntimes)
        {
            if (string.Equals(known.Name, name, StringComparison.Ordinal))
            {
                return KnownRuntimes;
            }
        }

        return [.. KnownRuntimes, new(name, $"{name} (custom)")];
    }

    /// <summary>Explains what the chosen runtime isolates.</summary>
    /// <param name="runtime">Runtime name.</param>
    /// <returns>One-line hint.</returns>
    protected static string RuntimeHint(string runtime) => runtime.Trim() switch
    {
        "" => "Shares this machine's kernel, like most containers. Good for most people.",
        "runsc" => "Runs the agent on gVisor's own kernel in user space, so a kernel bug in the container cannot reach your machine. "
            + "Needs runsc with Docker or rootful Podman; with rootless Podman, choose libkrun instead.",
        "krun" => "Runs the container in a tiny virtual machine with its own kernel. Needs KVM and the crun-krun package.",
        "kata" => "Runs the container in a lightweight virtual machine with its own kernel. Needs KVM and Kata Containers.",
        _ => "A custom runtime registered with your container engine.",
    };

    /// <summary>Explains what the agent can reach with the chosen network.</summary>
    /// <param name="mode">Network choice.</param>
    /// <returns>One-line hint.</returns>
    protected static string NetworkHint(SandboxNetworkMode mode) => mode switch
    {
        SandboxNetworkMode.AllowList => "Uses the prr-agents network and prr-egress proxy from docker/egress. The agent can only reach the sites in allowed-domains.txt.",
        SandboxNetworkMode.FullInternet => "The agent can reach any site. Simple, but a hijacked agent could send data anywhere.",
        SandboxNetworkMode.None => "No network at all. Hosted models will not work; use a local model.",
        _ => "Use a network and proxy you set up yourself.",
    };

    /// <summary>One entry in the runtime list.</summary>
    /// <param name="Name">Runtime name passed to <c>--runtime</c>; empty for the engine default.</param>
    /// <param name="Label">Text shown in the list.</param>
    [DebuggerDisplay("RuntimeChoice: {Name}")]
    protected sealed record RuntimeChoice(string Name, string Label);
}
