// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Agents;

/// <summary>
/// Wraps an agent process in a hardened, throw-away container run with any Docker-compatible CLI (Docker, Podman,
/// nerdctl, Finch). The only host folder the container sees is the checkout, mounted read-only. The review is read
/// from the agent's standard output.
/// </summary>
public static class AgentContainerCommand
{
    /// <summary>Folder the checkout is mounted at inside the container.</summary>
    private const string WorkspacePathValue = "/workspace";

    /// <summary>File inside the container's private <c>/tmp</c> for agents that also write their answer to a file.</summary>
    private const string ScratchOutputPathValue = "/tmp/review.md";

    /// <summary>Home folder used when a sign-in volume is mounted.</summary>
    private const string AgentHomePath = "/agent-home";

    /// <summary>Label put on every agent container so they are easy to find and clean up.</summary>
    private const string ContainerLabel = "io.github.glennawatson.pull-request-reviewer=agent";

    /// <summary>In-memory home used when no sign-in volume is set; sticky and world-writable like <c>/tmp</c> so the image's user can write to it.</summary>
    private const string HomeTmpMount = "/agent-home:rw,nosuid,nodev,size=256m,mode=1777";

    /// <summary>Option that sets a container variable.</summary>
    private const string EnvOption = "--env";

    /// <summary>Option that mounts a folder or volume.</summary>
    private const string VolumeOption = "--volume";

    /// <summary>Longest accepted image, network or volume name.</summary>
    private const int MaxNameLength = 255;

    /// <summary>Lowest memory limit accepted, in megabytes.</summary>
    private const int MinMemoryMegabytes = 256;

    /// <summary>Lowest process limit accepted.</summary>
    private const int MinProcesses = 64;

    /// <summary>Smallest CPU limit accepted.</summary>
    private const double MinCpus = 0.25;

    /// <summary>Largest CPU limit accepted.</summary>
    private const double MaxCpus = 256;

    /// <summary>Smallest in-memory <c>/tmp</c> accepted, in megabytes.</summary>
    private const int MinTmpMegabytes = 64;

    /// <summary>Largest in-memory <c>/tmp</c> accepted, in megabytes.</summary>
    private const int MaxTmpMegabytes = 65_536;

    /// <summary>Length of a Windows drive prefix such as <c>C:</c>.</summary>
    private const int DrivePrefixLength = 2;

    /// <summary>Credential, locale and time zone variables passed into the container by name, so their values never appear in a process list.</summary>
    private static readonly HashSet<string> ForwardedVariableNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY", "OPENAI_BASE_URL", "GEMINI_API_KEY", "LANG", "TZ",
    ];

    /// <summary>Prefixes of forwarded variables.</summary>
    private static readonly string[] ForwardedVariablePrefixes = ["ANTHROPIC_", "LC_"];

    /// <summary>Host variables the container CLI itself needs to start and find its engine. They are not passed into the container.</summary>
    private static readonly HashSet<string> EngineVariableNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "PATH", "HOME", "USER", "LOGNAME", "XDG_RUNTIME_DIR", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "TMPDIR", "SystemRoot",
        "USERPROFILE", "APPDATA", "LOCALAPPDATA", "ProgramData", "ProgramFiles", "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY",
        "DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_CONFIG", "DOCKER_CERT_PATH", "DOCKER_TLS_VERIFY", "CONTAINER_HOST",
        "CONTAINER_CONNECTION", "CONTAINER_SSHKEY", "CONTAINERS_CONF", "CONTAINERS_REGISTRIES_CONF",
        "CONTAINERS_STORAGE_CONF", "NERDCTL_TOML", "CONTAINERD_ADDRESS", "CONTAINERD_NAMESPACE", "DBUS_SESSION_BUS_ADDRESS",
    ];

    /// <summary>Proxy variable names set inside the container; tools differ on upper or lower case.</summary>
    private static readonly string[] ProxyVariableNames = ["HTTPS_PROXY", "HTTP_PROXY", "https_proxy", "http_proxy"];

    /// <summary>Gets the folder the checkout is mounted at inside the container.</summary>
    public static string WorkspacePath => WorkspacePathValue;

    /// <summary>Gets the file inside the container's private <c>/tmp</c> that agents may also write their answer to.</summary>
    public static string ScratchOutputPath => ScratchOutputPathValue;

    /// <summary>Builds the container run that executes <paramref name="agentProcess"/>.</summary>
    /// <param name="agentProcess">Agent process built with container paths (<see cref="WorkspacePath"/>).</param>
    /// <param name="settings">Container settings.</param>
    /// <param name="hostCheckoutDirectory">Checkout folder on the host, mounted read-only.</param>
    /// <param name="containerName">Unique container name, used to remove it if the run is cancelled.</param>
    /// <param name="hostEnvironment">Current host environment.</param>
    /// <returns>The container CLI process.</returns>
    /// <exception cref="ArgumentException">Thrown when a setting is not safe to pass to the container CLI.</exception>
    public static ProcessSpec Build(
        ProcessSpec agentProcess,
        AgentContainerSettings settings,
        string hostCheckoutDirectory,
        string containerName,
        IReadOnlyDictionary<string, string?> hostEnvironment)
    {
        ArgumentNullException.ThrowIfNull(agentProcess);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        Validate(settings);
        RequireMountablePath(hostCheckoutDirectory, nameof(hostCheckoutDirectory));
        RequireName(containerName, nameof(containerName));

        var args = new List<string>
        {
            "run", "--rm", "--name", containerName, "--label", ContainerLabel,
            "--read-only",
            "--cap-drop", "ALL",
            "--security-opt", "no-new-privileges",
            "--pids-limit", settings.MaxProcesses.ToString(CultureInfo.InvariantCulture),
            "--memory", string.Create(CultureInfo.InvariantCulture, $"{settings.MemoryMegabytes}m"),
            "--tmpfs", string.Create(CultureInfo.InvariantCulture, $"/tmp:rw,nosuid,nodev,size={settings.TmpMegabytes}m"),

            // "z" relabels the checkout for SELinux hosts such as Fedora and RHEL; other hosts ignore it.
            VolumeOption, $"{hostCheckoutDirectory}:{WorkspacePathValue}:ro,z",
            "--workdir", WorkspacePathValue,
        };

        AddOptionalSettings(args, settings);
        var engineEnvironment = AddForwardedVariables(args, hostEnvironment);

        args.Add(settings.Image.Trim());
        args.Add(agentProcess.FileName);
        args.AddRange(agentProcess.Arguments);

        return new(settings.Engine.Trim(), args, WorkingDirectory: null, engineEnvironment, InheritEnvironment: false);
    }

    /// <summary>Builds the command that force-removes <paramref name="containerName"/> after a run.</summary>
    /// <param name="settings">Container settings.</param>
    /// <param name="containerName">Container name.</param>
    /// <param name="hostEnvironment">Current host environment.</param>
    /// <returns>The removal process.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="containerName"/> is not a valid name.</exception>
    public static ProcessSpec BuildRemove(AgentContainerSettings settings, string containerName, IReadOnlyDictionary<string, string?> hostEnvironment)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        RequireName(containerName, nameof(containerName));
        return new(settings.Engine.Trim(), ["rm", "--force", containerName], WorkingDirectory: null, ReadEngineEnvironment(hostEnvironment), InheritEnvironment: false);
    }

    /// <summary>Checks that every setting is safe to pass to the container CLI.</summary>
    /// <param name="settings">Container settings.</param>
    /// <exception cref="ArgumentException">Thrown when a value could be read as an option or is out of range.</exception>
    public static void Validate(AgentContainerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        RequireEngine(settings.Engine);
        RequireImage(settings.Image);
        RequireOptionalName(settings.Network, nameof(settings.Network));
        RequireHomeVolume(settings.HomeVolume);
        RequireProxy(settings.HttpsProxy);

        if (settings.MemoryMegabytes < MinMemoryMegabytes)
        {
            throw new ArgumentException($"The memory limit must be at least {MinMemoryMegabytes} MB.", nameof(settings));
        }

        if (settings.MaxProcesses < MinProcesses)
        {
            throw new ArgumentException($"The process limit must be at least {MinProcesses}.", nameof(settings));
        }

        ValidateLimits(settings);
    }

    /// <summary>Removes a Windows drive letter such as <c>C:</c>, the only colon a mount path may hold; Docker Desktop reads <c>C:\folder:/target</c> itself.</summary>
    /// <param name="path">Absolute host path.</param>
    /// <param name="isWindows">Whether the host is Windows; other hosts have no drive letters.</param>
    /// <returns>The path without its drive letter.</returns>
    internal static string StripDrivePrefix(string path, bool isWindows) =>
        isWindows && path.Length > DrivePrefixLength && path[1] == ':' ? path[DrivePrefixLength..] : path;

    /// <summary>Checks the runtime, CPU, <c>/tmp</c> and pull settings.</summary>
    /// <param name="settings">Container settings.</param>
    /// <exception cref="ArgumentException">Thrown when a value is out of range or not a valid name.</exception>
    private static void ValidateLimits(AgentContainerSettings settings)
    {
        RequireOptionalName(settings.Runtime, nameof(settings.Runtime));

        if (settings.Cpus is { } cpus && (double.IsNaN(cpus) || cpus < MinCpus || cpus > MaxCpus))
        {
            throw new ArgumentException($"The CPU limit must be between {MinCpus} and {MaxCpus}.", nameof(settings));
        }

        if (settings.TmpMegabytes is < MinTmpMegabytes or > MaxTmpMegabytes)
        {
            throw new ArgumentException($"The /tmp size must be between {MinTmpMegabytes} and {MaxTmpMegabytes} MB.", nameof(settings));
        }

        if (!Enum.IsDefined(settings.PullPolicy))
        {
            throw new ArgumentException("Choose when the image is downloaded.", nameof(settings));
        }
    }

    /// <summary>Adds the network, sign-in volume and proxy options that are set.</summary>
    /// <param name="args">Container arguments.</param>
    /// <param name="settings">Container settings.</param>
    private static void AddOptionalSettings(List<string> args, AgentContainerSettings settings)
    {
        AddIsolationAndPullSettings(args, settings);
        if (!string.IsNullOrWhiteSpace(settings.Network))
        {
            args.Add("--network");
            args.Add(settings.Network.Trim());
        }

        // The root file system is read-only, so the agent's home is the sign-in volume or a private in-memory folder.
        args.Add(EnvOption);
        args.Add($"HOME={AgentHomePath}");
        if (string.IsNullOrWhiteSpace(settings.HomeVolume))
        {
            args.Add("--tmpfs");
            args.Add(HomeTmpMount);
        }
        else
        {
            var volume = settings.HomeVolume.Trim();
            args.Add(VolumeOption);
            args.Add(Path.IsPathRooted(volume) ? $"{volume}:{AgentHomePath}:rw,z" : $"{volume}:{AgentHomePath}:rw");
        }

        if (string.IsNullOrWhiteSpace(settings.HttpsProxy))
        {
            return;
        }

        var proxy = settings.HttpsProxy.Trim();
        foreach (var name in ProxyVariableNames)
        {
            args.Add(EnvOption);
            args.Add($"{name}={proxy}");
        }

        args.Add(EnvOption);
        args.Add("NO_PROXY=localhost,127.0.0.1");

        // Node.js only honours the proxy variables for fetch when this is set.
        args.Add(EnvOption);
        args.Add("NODE_USE_ENV_PROXY=1");
    }

    /// <summary>Adds the runtime, CPU limit and pull policy when the owner set them; defaults add nothing.</summary>
    /// <param name="args">Container arguments.</param>
    /// <param name="settings">Container settings.</param>
    private static void AddIsolationAndPullSettings(List<string> args, AgentContainerSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.Runtime))
        {
            args.Add("--runtime");
            args.Add(settings.Runtime.Trim());
        }

        if (settings.Cpus is { } cpus)
        {
            args.Add("--cpus");
            args.Add(cpus.ToString("0.##", CultureInfo.InvariantCulture));
        }

        if (PullPolicyName(settings.PullPolicy) is not { } pull)
        {
            return;
        }

        args.Add("--pull");
        args.Add(pull);
    }

    /// <summary>Gets the <c>--pull</c> value for <paramref name="policy"/>.</summary>
    /// <param name="policy">Pull policy.</param>
    /// <returns>The value, or <see langword="null"/> for the engine's default.</returns>
    private static string? PullPolicyName(ContainerPullPolicy policy) => policy switch
    {
        ContainerPullPolicy.Missing => "missing",
        ContainerPullPolicy.Always => "always",
        ContainerPullPolicy.Never => "never",
        _ => null,
    };

    /// <summary>Adds <c>--env NAME</c> for each credential, locale and time zone variable that is set, and builds the CLI's own environment.</summary>
    /// <param name="args">Container arguments.</param>
    /// <param name="hostEnvironment">Current host environment.</param>
    /// <returns>Environment for the container CLI process.</returns>
    private static Dictionary<string, string?> AddForwardedVariables(List<string> args, IReadOnlyDictionary<string, string?> hostEnvironment)
    {
        var engineEnvironment = ReadEngineEnvironment(hostEnvironment);
        foreach (var (name, value) in hostEnvironment)
        {
            if (string.IsNullOrEmpty(value) || !IsForwarded(name))
            {
                continue;
            }

            // "--env NAME" without a value copies it from the CLI's own environment, keeping secrets off the command line.
            args.Add(EnvOption);
            args.Add(name);
            engineEnvironment[name] = value;
        }

        return engineEnvironment;
    }

    /// <summary>Keeps only the host variables the container CLI needs.</summary>
    /// <param name="hostEnvironment">Current host environment.</param>
    /// <returns>Environment for the container CLI process.</returns>
    private static Dictionary<string, string?> ReadEngineEnvironment(IReadOnlyDictionary<string, string?> hostEnvironment)
    {
        var engineEnvironment = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in hostEnvironment)
        {
            if (!string.IsNullOrEmpty(value) && EngineVariableNames.Contains(name))
            {
                engineEnvironment[name] = value;
            }
        }

        return engineEnvironment;
    }

    /// <summary>Checks whether <paramref name="name"/> is passed into the container.</summary>
    /// <param name="name">Variable name.</param>
    /// <returns><see langword="true"/> for credential, locale and time zone variables.</returns>
    private static bool IsForwarded(string name)
    {
        if (ForwardedVariableNames.Contains(name))
        {
            return true;
        }

        foreach (var prefix in ForwardedVariablePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks that the engine is a command name or an absolute path that cannot be read as an option.</summary>
    /// <param name="engine">Engine.</param>
    /// <exception cref="ArgumentException">Thrown when the engine is empty or starts with <c>-</c>.</exception>
    private static void RequireEngine(string? engine)
    {
        if (string.IsNullOrWhiteSpace(engine) || engine.TrimStart().StartsWith('-') || engine.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose a container CLI such as docker or podman.", nameof(engine));
        }
    }

    /// <summary>Checks that the image reference only uses registry, name, tag and digest characters.</summary>
    /// <param name="image">Image reference.</param>
    /// <exception cref="ArgumentException">Thrown when the reference is empty, too long or has other characters.</exception>
    private static void RequireImage(string? image)
    {
        var trimmed = image?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength || !char.IsAsciiLetterOrDigit(trimmed[0]))
        {
            throw new ArgumentException("Enter an image such as pull-request-reviewer-agent:dotnet.", nameof(image));
        }

        foreach (var ch in trimmed)
        {
            if (!IsImageChar(ch))
            {
                throw new ArgumentException($"The image name contains '{ch}', which is not allowed.", nameof(image));
            }
        }
    }

    /// <summary>Checks whether <paramref name="ch"/> can appear in an image reference.</summary>
    /// <param name="ch">Character.</param>
    /// <returns><see langword="true"/> for letters, digits and <c>. _ - / : @</c>.</returns>
    private static bool IsImageChar(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-' or '/' or ':' or '@';

    /// <summary>Checks an optional network or volume name.</summary>
    /// <param name="name">Optional name.</param>
    /// <param name="parameterName">Setting name for the error.</param>
    /// <exception cref="ArgumentException">Thrown when a set name is not valid.</exception>
    private static void RequireOptionalName(string? name, string parameterName)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            RequireName(name.Trim(), parameterName);
        }
    }

    /// <summary>Checks the sign-in volume, which is a named volume or an absolute host folder.</summary>
    /// <param name="homeVolume">Optional volume.</param>
    /// <exception cref="ArgumentException">Thrown when the value is not a valid name or path.</exception>
    private static void RequireHomeVolume(string? homeVolume)
    {
        if (string.IsNullOrWhiteSpace(homeVolume))
        {
            return;
        }

        var volume = homeVolume.Trim();
        if (Path.IsPathRooted(volume))
        {
            RequireMountablePath(volume, nameof(homeVolume));
            return;
        }

        RequireName(volume, nameof(homeVolume));
    }

    /// <summary>Checks the optional proxy URL.</summary>
    /// <param name="proxy">Optional proxy.</param>
    /// <exception cref="ArgumentException">Thrown when the value is not an http or https URL.</exception>
    private static void RequireProxy(string? proxy)
    {
        if (!string.IsNullOrWhiteSpace(proxy)
            && !WebUriParser.TryParse(proxy.Trim(), out _))
        {
            throw new ArgumentException("The proxy must be an http:// or https:// URL.", nameof(proxy));
        }
    }

    /// <summary>Checks a network, volume or container name.</summary>
    /// <param name="name">Name.</param>
    /// <param name="parameterName">Setting name for the error.</param>
    /// <exception cref="ArgumentException">Thrown when the name is empty, too long or has other characters.</exception>
    private static void RequireName(string? name, string parameterName)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || !char.IsAsciiLetterOrDigit(name[0]))
        {
            throw new ArgumentException($"{parameterName} must start with a letter or digit.", parameterName);
        }

        foreach (var ch in name)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '_' or '-'))
            {
                throw new ArgumentException($"{parameterName} contains '{ch}', which is not allowed.", parameterName);
            }
        }
    }

    /// <summary>Checks that <paramref name="path"/> is absolute and holds no characters the volume syntax uses.</summary>
    /// <param name="path">Host path.</param>
    /// <param name="parameterName">Setting name for the error.</param>
    /// <exception cref="ArgumentException">Thrown when the path is relative or holds <c>:</c>, <c>,</c> or a line break.</exception>
    private static void RequireMountablePath(string? path, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            throw new ArgumentException($"{parameterName} must be an absolute path.", parameterName);
        }

        var rest = StripDrivePrefix(path, OperatingSystem.IsWindows());
        if (rest.Contains(':', StringComparison.Ordinal) || path.Contains(',', StringComparison.Ordinal) || path.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException($"{parameterName} must not contain ':', ',' or a line break.", parameterName);
        }
    }
}
