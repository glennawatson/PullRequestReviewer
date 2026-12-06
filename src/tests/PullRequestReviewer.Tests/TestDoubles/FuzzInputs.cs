// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Generators for text a user could type into a setting, mixing random text with pieces known to break parsers.</summary>
internal static class FuzzInputs
{
    /// <summary>The allowed GitHub owner used by the edge settings.</summary>
    internal const string OwnerName = "reactiveui";

    /// <summary>Weight for the most common choice in a frequency mix.</summary>
    private const int Common = 4;

    /// <summary>Weight for a usual choice in a frequency mix.</summary>
    private const int Usual = 3;

    /// <summary>Weight for an even choice in a frequency mix.</summary>
    private const int Even = 2;

    /// <summary>Weight of ordinary settings against settings pushed past one limit.</summary>
    private const int Ordinary = 8;

    /// <summary>One more list entry than the settings allow.</summary>
    private const int OverListLimit = 501;

    /// <summary>One more extra agent option than the settings allow.</summary>
    private const int OverExtraArguments = 33;

    /// <summary>One more character than an extra agent option allows.</summary>
    private const int OverOptionChars = 501;

    /// <summary>One more character than a token allows.</summary>
    private const int OverTokenChars = 8193;

    /// <summary>One more character than a model or program name allows.</summary>
    private const int OverNameChars = 201;

    /// <summary>One more character than the review guidance allows.</summary>
    private const int OverInstructionChars = 4001;

    /// <summary>Character used to fill over-long text.</summary>
    private const char Filler = (char)0x61;

    /// <summary>An enum value no enum in the app defines.</summary>
    private const int UndefinedEnum = 999;

    /// <summary>A port used for both listeners, which the settings refuse.</summary>
    private const int ClashingPort = 5190;

    /// <summary>Changes that each push valid-looking settings past exactly one limit or onto one rare path.</summary>
    private static readonly Func<ReviewerSettings, ReviewerSettings>[] Edges =
    [
        static s => s with { AllowedOwners = Many(OwnerName, OverListLimit) },
        static s => s with { AllowedRepositories = Many("reactiveui/ReactiveUI", OverListLimit) },
        static s => s with { LocalLocations = Many(new LocalRepoLocation(OwnerName, "/tmp"), OverListLimit) },
        static s => s with { Tunnel = s.Tunnel with { CloudflareAllowedEmails = Many("alice@example.com", OverListLimit) } },
        static s => s with { Tunnel = s.Tunnel with { CloudflareAllowedEmails = ["alice@example.com", "Alice <alice@example.com>"] } },
        static s => s with { Agent = s.Agent with { ExtraArguments = Many("--verbose", OverExtraArguments) } },
        static s => s with { Agent = s.Agent with { ExtraArguments = [new(Filler, OverOptionChars)] } },
        static s => s with { Agent = s.Agent with { Kind = (AgentKind)UndefinedEnum } },
        static s => s with { Agent = s.Agent with { Effort = (ReviewEffort)UndefinedEnum } },
        static s => s with { Agent = s.Agent with { Model = new(Filler, OverNameChars) } },
        static s => s with { Agent = s.Agent with { ExecutablePath = "claude" } },
        static s => s with { Agent = s.Agent with { ExecutablePath = new(Filler, OverNameChars) } },
        static s => s with { Agent = s.Agent with { ExecutablePath = "/no/such/agent", Container = AgentContainerSettings.Default with { Enabled = false } } },
        static s => s with { Agent = s.Agent with { ExecutablePath = "/no/such/agent", Container = AgentContainerSettings.Default with { Enabled = true } } },
        static s => s with { Agent = s.Agent with { Container = AgentContainerSettings.Default with { Enabled = true } } },
        static s => s with { Agent = s.Agent with { Container = AgentContainerSettings.Default with { Enabled = true, PullPolicy = (ContainerPullPolicy)UndefinedEnum } } },
        static s => s with { Agent = s.Agent with { ReviewInstructions = new(Filler, OverInstructionChars) } },
        static s => s with { LocalLocations = [new(OwnerName, Path.GetTempPath()), new("reactiveui/ReactiveUI", Path.GetTempPath())] },
        static s => s with { Tunnel = s.Tunnel with { Provider = (TunnelKind)UndefinedEnum } },
        static s => s with { Tunnel = s.Tunnel with { DevTunnelAuth = (DevTunnelAuthMode)UndefinedEnum } },
        static s => s with { Tunnel = s.Tunnel with { CloudflareTunnelToken = new(Filler, OverTokenChars) } },
        static s => s with { Tunnel = s.Tunnel with { NgrokAuthToken = new(Filler, OverTokenChars) } },
        static s => s with { Tunnel = s.Tunnel with { NgrokOAuthProvider = "GitHub" } },
        static s => s with { ListenPort = ClashingPort, GuestListenPort = ClashingPort },
        static s => s with { ListenPort = -1 },
    ];

    /// <summary>Pieces that often break URL, path, option and name parsing, plus words the app looks for.</summary>
    private static readonly string[] Fragments =
    [
        string.Empty, " ", "\t", "\n", "\r", "\0", "\u001b", "\u202e", "\u00a0", "-", "--", "--privileged", "--network=host", "=", "/", "//", "\\", "\\\\",
        "\\\\server\\share", "..", "../", "~", ".", ":", "C:", "C:\\", "D:", "\\\\?\\", "%2e%2e", "%00", "%20", "@", "#", "?", "&", ";", "|", "$(", "`", "'", "\"",
        "https://", "http://", "ftp://", "file://", "javascript:", "github.com", "reactiveui", "ReactiveUI", "pull", "42", "0", "-1", "2147483648", "example.com",
        "localhost", "127.0.0.1", "[::1]", "a", "Z", "_", "é", "日本",
        "prr_", "OPEN", "CLOSED", "MERGED", "true", "false", "owner/repo#42", "https://github.com/reactiveui/ReactiveUI/pull/42", "--verbose", "--restricted",
        "--resume", "--color=never", "docker", "podman", "krun", "runsc", "kata", "sonnet", "ghp_", "github_pat_", "sk-ant-", "-----BEGIN", "trycloudflare.com",
        "ngrok-free.app", "devtunnels.ms", "ts.net", ".git", "CLAUDE.md", "AGENTS.md", ".claude", "/workspace", "alice@example.com", "Bearer ",
    ];

    /// <summary>Addresses the app treats in different ways.</summary>
    private static readonly string[] Addresses =
    [
        "https://reviews.example.com", "https://reviews.example.com/", "http://127.0.0.1:5180/", "http://127.0.0.1:5181/", "http://localhost:5181",
        "https://demo.trycloudflare.com", "https://x.ngrok-free.app", "https://abc.devtunnels.ms", "https://host.tail1234.ts.net", "https://user:pw@example.com",
        "https://example.com/?q=1", "https://example.com/#frag", "ftp://example.com", "file:///etc/passwd", "https://github.com/reactiveui/ReactiveUI/pull/42",
        "https://github.com/reactiveui/ReactiveUI/pull/42/files", "http://[::1]:5181", "https://evil.example",
    ];

    /// <summary>Gets text built from random characters, or from known troublesome pieces joined together.</summary>
    public static Gen<string> Text { get; } = Gen.OneOf(
        Gen.String,
        Gen.String.AlphaNumeric,
        Gen.OneOf(Fragments).Array[0, 8].Select(string.Concat),
        Gen.OneOf(Fragments));

    /// <summary>Gets a valid GitHub owner or repository name.</summary>
    public static Gen<string> GitHubName { get; } =
        Gen.Select(Gen.Char.AlphaNumeric, Gen.String[Gen.Char["abcXYZ019-_"], 0, 20], static (first, rest) => first + rest);

    /// <summary>Gets a valid <c>owner/repo</c> name.</summary>
    public static Gen<string> Slug { get; } = Gen.Select(GitHubName, GitHubName, static (owner, repo) => $"{owner}/{repo}");

    /// <summary>Gets an address, either one the app treats specially or one built from fuzz text.</summary>
    public static Gen<string> Address { get; } = Gen.OneOf(Gen.OneOf(Addresses), Text.Select(static t => $"https://{t}"));

    /// <summary>Gets an absolute address.</summary>
    public static Gen<Uri> AnyUri { get; } = Address.Select(static a => Uri.TryCreate(a, UriKind.Absolute, out var uri) ? uri : new Uri("https://reviews.example.com/"));

    /// <summary>Gets text, or nothing at all.</summary>
    public static Gen<string?> OptionalText { get; } = Gen.Frequency((Common, Text.Select(static t => (string?)t)), (1, Gen.Const((string?)null)));

    /// <summary>Gets container settings with any text in each field.</summary>
    public static Gen<AgentContainerSettings> Container { get; } = Gen.Select(
        Gen.Frequency((Usual, Gen.OneOf("docker", "podman", "nerdctl", "finch")), (1, Text)),
        Gen.Frequency((Usual, Gen.Const("pull-request-reviewer-agent:dotnet")), (1, Text)),
        Gen.Frequency((Even, Gen.OneOf((string?)null, "none", "bridge", "prr-net")), (1, OptionalText)),
        Gen.Frequency((Even, Gen.OneOf((string?)null, "http://proxy.example:3128", "https://proxy.example")), (1, OptionalText)),
        Gen.Frequency((Even, Gen.OneOf((string?)null, "prr-agent-home", "/home/reviewer/.prr-agent")), (1, OptionalText)),
        Gen.Frequency((Even, Gen.OneOf((string?)null, "krun", "runsc", "kata")), (1, OptionalText)),
        Gen.Select(
            Gen.Bool,
            Gen.Enum<ContainerPullPolicy>(),
            Gen.Int[-1, 9_000],
            Gen.Int[-1, 9_000],
            Gen.Frequency((Even, Gen.Double[0.25, 8].Nullable()), (1, Gen.Double[-1, 300].Nullable())),
            Gen.Int[-1, 70_000]),
        static (engine, image, network, proxy, home, runtime, more) => AgentContainerSettings.Default with
        {
            Enabled = more.Item1,
            Engine = engine,
            Image = image,
            Network = network,
            HttpsProxy = proxy,
            HomeVolume = home,
            Runtime = runtime,
            PullPolicy = more.Item2,
            TmpMegabytes = more.Item3,
            MaxProcesses = more.Item4,
            Cpus = more.Item5,
            MemoryMegabytes = more.Item6,
        });

    /// <summary>Gets agent settings with any text in each field.</summary>
    public static Gen<AgentSettings> Agent { get; } = Gen.Select(
        Gen.Frequency((Even, Gen.Const(AgentContainerSettings.Default)), (Usual, Container)),
        OptionalText,
        OptionalText,
        OptionalText,
        Gen.Frequency((Usual, Gen.OneOf("--verbose", "--color=never", "--skip-git-repo-check", "--exclude-dynamic-system-prompt-sections")), (1, Text)).Array[0, 3],
        Gen.Frequency((Usual, Gen.OneOf((string?)null, "ollama", "LMStudio", " lmstudio ")), (1, OptionalText)),
        Gen.Select(Gen.Enum<AgentKind>(), Gen.Enum<ReviewEffort>(), Gen.Int[-1, 1_500], Gen.Decimal[-1, 20_000].Nullable(), OptionalText),
        static (container, model, fallback, instructions, extra, localProvider, more) => AgentSettings.Default with
        {
            Container = container,
            Model = model,
            FallbackModel = fallback,
            ReviewInstructions = instructions,
            ExtraArguments = extra,
            LocalModelProvider = localProvider,
            Kind = more.Item1,
            Effort = more.Item2,
            TimeoutMinutes = more.Item3,
            MaxBudgetUsd = more.Item4,
            ExecutablePath = more.Item5,
        });

    /// <summary>Gets tunnel settings with any text in each field.</summary>
    public static Gen<TunnelSettings> Tunnel { get; } = Gen.Select(
        Gen.Frequency((Even, Address.Select(static a => (string?)a)), (1, OptionalText)),
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        Gen.Select(Gen.Enum<TunnelKind>(), Gen.Enum<DevTunnelAuthMode>(), Gen.Bool, Text.Array[0, 3]),
        static (url, domain, ngrokToken, cloudflareToken, organization, oauth, more) => ReviewerSettings.Default.Tunnel with
        {
            PublicBaseUrl = url,
            NgrokDomain = domain,
            NgrokAuthToken = ngrokToken,
            CloudflareTunnelToken = cloudflareToken,
            DevTunnelOrganization = organization,
            NgrokOAuthProvider = oauth,
            Provider = more.Item1,
            DevTunnelAuth = more.Item2,
            DevTunnelUseGitHubLogin = more.Item3,
            CloudflareAllowedEmails = more.Item4,
        });

    /// <summary>Gets whole settings with any text in the typed fields, now and then pushed past one limit.</summary>
    public static Gen<ReviewerSettings> Settings { get; } = Gen.Select(
        Agent,
        Tunnel,
        Gen.Frequency((Even, GitHubName), (1, Text)).Array[0, 3],
        Gen.Frequency((Even, Slug), (1, Text)).Array[0, 2],
        OptionalText,
        Gen.Select(Text, Text, static (target, path) => new LocalRepoLocation(target, path)).Array[0, 2],
        Gen.Select(Gen.Bool, Gen.OneOf(Gen.Const(0), Gen.Int[-1, 70_000]), Gen.OneOf(Gen.Const(0), Gen.Int[-1, 70_000]), Gen.Int[0, Edges.Length * Ordinary]),
        static (agent, tunnel, owners, repositories, token, locations, more) => WithEdge(more.Item4, ReviewerSettings.Default with
        {
            Agent = agent,
            Tunnel = tunnel,
            AllowedOwners = owners,
            AllowedRepositories = repositories,
            GitHubToken = token,
            LocalLocations = locations,
            AllowGuestPrivateRepositories = more.Item1,
            ListenPort = more.Item2,
            GuestListenPort = more.Item3,
        }));

    /// <summary>
    /// Pushes the default settings past one limit when <paramref name="edge"/> names one, and leaves the generated settings
    /// alone otherwise. The edge starts from the defaults because the checks stop at the first problem, and generated
    /// settings almost always have an earlier one.
    /// </summary>
    /// <param name="edge">Generated edge number; most are past the end of <see cref="Edges"/>.</param>
    /// <param name="settings">Generated settings.</param>
    /// <returns>The settings.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static ReviewerSettings WithEdge(int edge, ReviewerSettings settings) => edge < Edges.Length ? Edges[edge](ReviewerSettings.Default) : settings;

    /// <summary>Builds an array holding the same value many times.</summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="value">Value to repeat.</param>
    /// <param name="count">How many times.</param>
    /// <returns>The array.</returns>
    private static T[] Many<T>(T value, int count)
    {
        var items = new T[count];
        Array.Fill(items, value);
        return items;
    }
}
