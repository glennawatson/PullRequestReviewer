// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Runs each review's coding agent in its own short-lived, locked-down container instead of on the host.</summary>
/// <param name="Enabled">Whether reviews run the agent in a container.</param>
/// <param name="Engine">Docker-compatible container CLI: <c>docker</c>, <c>podman</c>, <c>nerdctl</c>, <c>finch</c>, or a full path to one.</param>
/// <param name="Image">Image holding the agent CLI and the language tools the reviews need.</param>
/// <param name="Network">Optional container network, such as an internal network that can only reach an egress proxy.</param>
/// <param name="HttpsProxy">Optional proxy URL set as <c>HTTPS_PROXY</c> and <c>HTTP_PROXY</c> inside the container.</param>
/// <param name="HomeVolume">Optional named volume or absolute host folder mounted as the agent's home, holding its sign-in.</param>
/// <param name="MemoryMegabytes">Memory limit in megabytes.</param>
/// <param name="MaxProcesses">Process limit, which stops fork bombs.</param>
/// <param name="Runtime">Optional OCI runtime such as <c>runsc</c> (gVisor), <c>krun</c> (libkrun microVM) or <c>kata</c>; <see langword="null"/> uses the engine's default.</param>
/// <param name="Cpus">Optional CPU limit, such as 2 or 1.5; <see langword="null"/> leaves CPU unlimited.</param>
/// <param name="TmpMegabytes">Size of the in-memory <c>/tmp</c> in megabytes.</param>
/// <param name="PullPolicy">When the engine downloads the image; <see cref="ContainerPullPolicy.EngineDefault"/> adds no option.</param>
[DebuggerDisplay("AgentContainerSettings: {Engine} {Image} (Enabled={Enabled})")]
public sealed record AgentContainerSettings(
    bool Enabled,
    string Engine,
    string Image,
    string? Network,
    string? HttpsProxy,
    string? HomeVolume,
    int MemoryMegabytes,
    int MaxProcesses,
    string? Runtime = null,
    double? Cpus = null,
    int TmpMegabytes = AgentContainerSettings.DefaultTmpMegabytesValue,
    ContainerPullPolicy PullPolicy = ContainerPullPolicy.EngineDefault)
{
    /// <summary>Default memory limit in megabytes.</summary>
    private const int DefaultMemoryMegabytesValue = 4096;

    /// <summary>Default process limit.</summary>
    private const int DefaultMaxProcessesValue = 512;

    /// <summary>Default in-memory <c>/tmp</c> size in megabytes.</summary>
    private const int DefaultTmpMegabytesValue = 1024;

    /// <summary>Gets the default memory limit in megabytes.</summary>
    public static int DefaultMemoryMegabytes => DefaultMemoryMegabytesValue;

    /// <summary>Gets the default process limit.</summary>
    public static int DefaultMaxProcesses => DefaultMaxProcessesValue;

    /// <summary>Gets the default in-memory <c>/tmp</c> size in megabytes.</summary>
    public static int DefaultTmpMegabytes => DefaultTmpMegabytesValue;

    /// <summary>Gets the default settings: off, using Docker and the agent image built from <c>docker/agent.Dockerfile</c>.</summary>
    public static AgentContainerSettings Default { get; } = new(
        Enabled: false,
        Engine: "docker",
        Image: "pull-request-reviewer-agent:dotnet",
        Network: null,
        HttpsProxy: null,
        HomeVolume: null,
        DefaultMemoryMegabytesValue,
        DefaultMaxProcessesValue);
}
