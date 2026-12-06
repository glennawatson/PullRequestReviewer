// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Cryptography;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="AgentContainerCommand"/>.</summary>
[DebuggerDisplay("AgentContainerCommandTests")]
public sealed class AgentContainerCommandTests
{
    /// <summary>Host checkout folder.</summary>
    private const string Checkout = "/tmp/pull-request-reviewer/run/repo";

    /// <summary>Container name.</summary>
    private const string ContainerName = "prr-agent-abc123";

    /// <summary>GitHub token variable that must never reach the container.</summary>
    private const string GitHubTokenName = "GH_TOKEN";

    /// <summary>Position of the image counted back from the agent arguments (image, then the agent binary).</summary>
    private const int ImageOffsetFromEnd = 2;

    /// <summary>Memory limit below the floor.</summary>
    private const int TinyMemoryMegabytes = 16;

    /// <summary>Process limit below the floor.</summary>
    private const int TinyProcessLimit = 4;

    /// <summary>CPU limit with a fraction.</summary>
    private const double FractionalCpus = 1.5;

    /// <summary>Scratch space size.</summary>
    private const int ScratchMegabytes = 2048;

    /// <summary>Whole CPU limit.</summary>
    private const double TwoCpus = 2;

    /// <summary>Random bytes in each made-up credential.</summary>
    private const int SecretBytes = 16;

    /// <summary>Made-up credential that must never reach the command line. It is random so it cannot be mistaken for a real one.</summary>
    private static readonly string SecretValue = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>Made-up GitHub token that must never leave the host.</summary>
    private static readonly string GitHubTokenValue = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>Gets an agent process built with container paths.</summary>
    private static ProcessSpec AgentProcess => new("claude", ["-p", "--restricted", "--", "Review it"], AgentContainerCommand.WorkspacePath);

    /// <summary>Gets a host environment with a credential, a GitHub token and engine variables.</summary>
    private static Dictionary<string, string?> HostEnvironment => new(StringComparer.Ordinal)
    {
        ["PATH"] = "/usr/bin",
        ["HOME"] = "/home/me",
        ["ANTHROPIC_API_KEY"] = SecretValue,
        [GitHubTokenName] = GitHubTokenValue,
        ["DOCKER_HOST"] = "unix:///run/user/1000/podman/podman.sock",
    };

    /// <summary>Verifies the run is locked down: read-only root, no capabilities, no privilege escalation, limits, and a read-only checkout.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_DefaultSettings_UsesHardenedRun()
    {
        var spec = AgentContainerCommand.Build(AgentProcess, AgentContainerSettings.Default with { Enabled = true }, Checkout, ContainerName, HostEnvironment);
        var args = spec.Arguments;

        await Assert.That(spec.FileName).IsEqualTo("docker");
        await Assert.That(args[0]).IsEqualTo("run");
        await Assert.That(args).Contains("--rm");
        await Assert.That(args).Contains("--read-only");
        await Assert.That(string.Join(' ', args)).Contains("--cap-drop ALL");
        await Assert.That(string.Join(' ', args)).Contains("--security-opt no-new-privileges");
        await Assert.That(string.Join(' ', args)).Contains("--pids-limit 512");
        await Assert.That(string.Join(' ', args)).Contains("--memory 4096m");
        await Assert.That(args).Contains($"{Checkout}:/workspace:ro,z");

        // The image comes straight before the agent command, so nothing after it is read as a container option.
        await Assert.That(args[args.Count - AgentProcess.Arguments.Count - 1]).IsEqualTo("claude");
        await Assert.That(args[args.Count - AgentProcess.Arguments.Count - ImageOffsetFromEnd]).IsEqualTo(AgentContainerSettings.Default.Image);
        await Assert.That(args[^1]).IsEqualTo("Review it");
    }

    /// <summary>Verifies credentials are passed by name only, and the GitHub token is never passed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_Credentials_ForwardedByNameOnly()
    {
        var spec = AgentContainerCommand.Build(AgentProcess, AgentContainerSettings.Default with { Enabled = true }, Checkout, ContainerName, HostEnvironment);
        var joined = string.Join(' ', spec.Arguments);

        await Assert.That(joined).Contains("--env ANTHROPIC_API_KEY");
        await Assert.That(joined).DoesNotContain(SecretValue);
        await Assert.That(joined).DoesNotContain(GitHubTokenName);
        await Assert.That(spec.Environment!["ANTHROPIC_API_KEY"]).IsEqualTo(SecretValue);
        await Assert.That(spec.Environment.ContainsKey(GitHubTokenName)).IsFalse();
        await Assert.That(spec.Environment.ContainsKey("DOCKER_HOST")).IsTrue();
        await Assert.That(spec.InheritEnvironment).IsFalse();
    }

    /// <summary>Verifies the network, proxy and sign-in volume options.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_NetworkProxyAndHomeVolume_AreApplied()
    {
        var settings = AgentContainerSettings.Default with
        {
            Enabled = true,
            Engine = "podman",
            Network = "prr-agents",
            HttpsProxy = "http://prr-egress:3128",
            HomeVolume = "prr-claude-home",
        };

        var joined = string.Join(' ', AgentContainerCommand.Build(AgentProcess, settings, Checkout, ContainerName, HostEnvironment).Arguments);

        await Assert.That(joined).Contains("--network prr-agents");
        await Assert.That(joined).Contains("--env HTTPS_PROXY=http://prr-egress:3128");
        await Assert.That(joined).Contains("--volume prr-claude-home:/agent-home:rw");
        await Assert.That(joined).Contains("--env HOME=/agent-home");
    }

    /// <summary>Verifies values that could be read as options, or that break the volume syntax, are refused.</summary>
    /// <param name="image">Image.</param>
    /// <param name="network">Network.</param>
    /// <param name="homeVolume">Sign-in volume.</param>
    /// <param name="proxy">Proxy.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("--privileged", null, null, null)]
    [Arguments("image;rm -rf /", null, null, null)]
    [Arguments("image!", null, null, null)]
    [Arguments("agent:dotnet", "--network=host", null, null)]
    [Arguments("agent:dotnet", null, "../escape", null)]
    [Arguments("agent:dotnet", null, "/etc:/host", null)]
    [Arguments("agent:dotnet", null, null, "file:///etc/passwd")]
    public async Task Validate_UnsafeValues_Throw(string image, string? network, string? homeVolume, string? proxy)
    {
        var settings = AgentContainerSettings.Default with { Enabled = true, Image = image, Network = network, HomeVolume = homeVolume, HttpsProxy = proxy };

        await Assert.That(() => AgentContainerCommand.Validate(settings)).Throws<ArgumentException>();
    }

    /// <summary>Verifies limits below the floor are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_TinyLimits_Throw()
    {
        await Assert.That(static () => AgentContainerCommand.Validate(AgentContainerSettings.Default with { MemoryMegabytes = TinyMemoryMegabytes })).Throws<ArgumentException>();
        await Assert.That(static () => AgentContainerCommand.Validate(AgentContainerSettings.Default with { MaxProcesses = TinyProcessLimit })).Throws<ArgumentException>();
    }

    /// <summary>Verifies the runtime, CPU limit, scratch size and pull policy are passed when set.</summary>
    /// <param name="policy">Pull policy.</param>
    /// <param name="expected">Expected <c>--pull</c> value.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(ContainerPullPolicy.Missing, "missing")]
    [Arguments(ContainerPullPolicy.Always, "always")]
    [Arguments(ContainerPullPolicy.Never, "never")]
    public async Task Build_IsolationAndPullOptions_AreAddedWhenSet(ContainerPullPolicy policy, string expected)
    {
        var settings = AgentContainerSettings.Default with { Runtime = " krun ", Cpus = FractionalCpus, TmpMegabytes = ScratchMegabytes, PullPolicy = policy };

        var joined = string.Join(' ', AgentContainerCommand.Build(AgentProcess, settings, Checkout, ContainerName, HostEnvironment).Arguments);

        await Assert.That(joined).Contains("--runtime krun");
        await Assert.That(joined).Contains("--cpus 1.5");
        await Assert.That(joined).Contains("--tmpfs /tmp:rw,nosuid,nodev,size=2048m");
        await Assert.That(joined).Contains($"--pull {expected}");
    }

    /// <summary>Verifies default settings add no runtime, CPU or pull options, keeping the command minimal.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_DefaultSettings_AddNoOptionalOptions()
    {
        var args = AgentContainerCommand.Build(AgentProcess, AgentContainerSettings.Default, Checkout, ContainerName, HostEnvironment).Arguments;

        await Assert.That(args).DoesNotContain("--runtime");
        await Assert.That(args).DoesNotContain("--cpus");
        await Assert.That(args).DoesNotContain("--pull");
        await Assert.That(args).DoesNotContain("--network");
        await Assert.That(args).Contains("/agent-home:rw,nosuid,nodev,size=256m,mode=1777");
    }

    /// <summary>Verifies an absolute sign-in folder is relabelled for SELinux, like the checkout.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_AbsoluteHomeFolder_IsRelabelled()
    {
        var settings = AgentContainerSettings.Default with { HomeVolume = "/var/lib/prr-home" };

        var args = AgentContainerCommand.Build(AgentProcess, settings, Checkout, ContainerName, HostEnvironment).Arguments;

        await Assert.That(args).Contains("/var/lib/prr-home:/agent-home:rw,z");
    }

    /// <summary>Verifies a relative checkout folder is refused.</summary>
    /// <param name="checkout">Checkout folder.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("relative/repo")]
    [Arguments("")]
    public async Task Build_RelativeCheckout_Throws(string checkout) =>
        await Assert.That(() => AgentContainerCommand.Build(AgentProcess, AgentContainerSettings.Default, checkout, ContainerName, HostEnvironment)).Throws<ArgumentException>();

    /// <summary>Verifies CPU, scratch and pull values out of range are refused.</summary>
    /// <param name="cpus">CPU limit.</param>
    /// <param name="tmpMegabytes">Scratch size.</param>
    /// <param name="policy">Pull policy number.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(double.NaN, 1024, 0)]
    [Arguments(0.1, 1024, 0)]
    [Arguments(1000.0, 1024, 0)]
    [Arguments(2.0, 10, 0)]
    [Arguments(2.0, 100_000, 0)]
    [Arguments(2.0, 1024, 99)]
    public async Task Validate_OutOfRangeLimits_Throw(double cpus, int tmpMegabytes, int policy)
    {
        var settings = AgentContainerSettings.Default with { Cpus = cpus, TmpMegabytes = tmpMegabytes, PullPolicy = (ContainerPullPolicy)policy };

        await Assert.That(() => AgentContainerCommand.Validate(settings)).Throws<ArgumentException>();
    }

    /// <summary>Verifies an engine that is empty, looks like an option or spans lines is refused.</summary>
    /// <param name="engine">Engine.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" -it")]
    [Arguments("docker\nrm")]
    public async Task Validate_UnsafeEngine_Throws(string engine) =>
        await Assert.That(() => AgentContainerCommand.Validate(AgentContainerSettings.Default with { Engine = engine })).Throws<ArgumentException>();

    /// <summary>Verifies a missing image or names with characters outside the allowed set are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_MissingImageOrBadNames_Throw()
    {
        await Assert.That(static () => AgentContainerCommand.Validate(AgentContainerSettings.Default with { Image = null! })).Throws<ArgumentException>();
        await Assert.That(static () => AgentContainerCommand.Validate(AgentContainerSettings.Default with { Network = "prr$net" })).Throws<ArgumentException>();
        await Assert.That(static () => AgentContainerCommand.Validate(AgentContainerSettings.Default with { Runtime = "run sc" })).Throws<ArgumentException>();
    }

    /// <summary>Verifies registry, tag and digest characters are accepted in images, and dots and underscores in names.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_RegistryImageAndDottedNames_Pass()
    {
        var settings = AgentContainerSettings.Default with
        {
            Image = "registry.example.com/team_x/agent-img:tag@sha256:abc",
            Network = "prr_agents.v2",
            Runtime = "io.containerd.runsc.v1",
            HomeVolume = "/var/lib/prr-home",
            Cpus = TwoCpus,
        };

        await Assert.That(() => AgentContainerCommand.Validate(settings)).ThrowsNothing();
    }

    /// <summary>Verifies only a Windows drive letter is removed before the colon check.</summary>
    /// <param name="path">Path.</param>
    /// <param name="isWindows">Whether the host is Windows.</param>
    /// <param name="expected">Expected result.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(@"C:\checkout", true, @"\checkout")]
    [Arguments("C:", true, "C:")]
    [Arguments(@"\\server\share", true, @"\\server\share")]
    [Arguments(@"C:\checkout", false, @"C:\checkout")]
    public async Task StripDrivePrefix_OnlyRemovesWindowsDriveLetters(string path, bool isWindows, string expected) =>
        await Assert.That(AgentContainerCommand.StripDrivePrefix(path, isWindows)).IsEqualTo(expected);

    /// <summary>Verifies the clean-up command force-removes the named container.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildRemove_ForceRemovesByName()
    {
        var spec = AgentContainerCommand.BuildRemove(AgentContainerSettings.Default with { Engine = "nerdctl" }, ContainerName, HostEnvironment);

        await Assert.That(spec.FileName).IsEqualTo("nerdctl");
        await Assert.That(spec.Arguments).IsEquivalentTo(["rm", "--force", ContainerName]);
    }
}
