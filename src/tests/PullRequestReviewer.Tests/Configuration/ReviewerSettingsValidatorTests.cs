// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Configuration;

/// <summary>Tests for <see cref="ReviewerSettingsValidator"/>.</summary>
[DebuggerDisplay("ReviewerSettingsValidatorTests")]
public sealed class ReviewerSettingsValidatorTests
{
    /// <summary>GitHub owner used in the tests.</summary>
    private const string Owner = "reactiveui";

    /// <summary>Length over the path limit.</summary>
    private const int TooLongPath = 5000;

    /// <summary>Length over the model and program name limit.</summary>
    private const int TooLongName = 300;

    /// <summary>Length over the token limit.</summary>
    private const int TooLongToken = 9000;

    /// <summary>Owner port used in the tests.</summary>
    private const int OwnerPort = 6000;

    /// <summary>Highest TCP port.</summary>
    private const int TopPort = 65_535;

    /// <summary>Number of entries over every list limit.</summary>
    private const int TooManyEntries = 501;

    /// <summary>Length over the review guidance limit.</summary>
    private const int TooLongGuidance = 4001;

    /// <summary>A spending limit over the cap.</summary>
    private const decimal HugeBudget = 50_000M;

    /// <summary>Number of extra agent options over the limit.</summary>
    private const int TooManyOptions = 33;

    /// <summary>A time limit over one day.</summary>
    private const int TooLongTimeout = 2000;

    /// <summary>An enum value that is not defined.</summary>
    private const int UndefinedEnumValue = 99;

    /// <summary>Gets settings for a temporary folder that exists.</summary>
    private static string ExistingFolder => Path.GetTempPath();

    /// <summary>Verifies the defaults are valid, and that a fully filled-in, sensible set of settings is valid.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_DefaultsAndSensibleValues_AreValid()
    {
        var settings = ReviewerSettings.Default with
        {
            AllowedOwners = [Owner],
            AllowedRepositories = ["glennawatson/PullRequestReviewer"],
            LocalLocations = [new(Owner, ExistingFolder)],
            ListenPort = OwnerPort,
            GitHubToken = "ghp_abc123",
            Agent = AgentSettings.Default with
            {
                Model = "claude-sonnet-5-5[1m]",
                FallbackModel = "sonnet,haiku",
                ReviewInstructions = "Check threading.\nCheck disposal.",
                ExecutablePath = "claude",
                ExtraArguments = ["--verbose"],
                Container = AgentContainerSettings.Default with { Enabled = true },
            },
            Tunnel = TunnelSettings.Default with
            {
                PublicBaseUrl = "https://reviews.example.com",
                NgrokDomain = "reviews.ngrok.app",
                NgrokOAuthProvider = "GitHub",
                DevTunnelOrganization = Owner,
                CloudflareTunnelToken = "eyJhIjoi+abc/def==",
                NgrokAuthToken = "2abc_DEF-ghi",
                CloudflareAllowedEmails = ["dev@example.com"],
            },
        };

        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default)).IsNull();
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(settings)).IsNull();
        await Assert.That(() => ReviewerSettingsValidator.Validate(settings)).ThrowsNothing();
    }

    /// <summary>Verifies ports out of range, or equal ports, are refused.</summary>
    /// <param name="ownerPort">Owner port.</param>
    /// <param name="guestPort">Collaborator port.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(-1, 0)]
    [Arguments(TopPort, 0)]
    [Arguments(0, TopPort + 1)]
    [Arguments(OwnerPort, OwnerPort)]
    public async Task DescribeProblem_BadPorts_AreRefused(int ownerPort, int guestPort) =>
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { ListenPort = ownerPort, GuestListenPort = guestPort })).IsNotNull();

    /// <summary>Verifies invalid owners, repositories, tokens and over-long lists are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_BadAccessLists_AreRefused()
    {
        await AssertRefused(ReviewerSettings.Default with { AllowedOwners = ["-rf"] });
        await AssertRefused(ReviewerSettings.Default with { AllowedOwners = [.. Enumerable.Repeat("a", TooManyEntries)] });
        await AssertRefused(ReviewerSettings.Default with { AllowedRepositories = ["not a repo"] });
        await AssertRefused(ReviewerSettings.Default with { GitHubToken = "ghp abc\n" });
    }

    /// <summary>Verifies local folders must name an owner and be an existing, local, fully qualified folder.</summary>
    /// <param name="target">Owner or owner/repo.</param>
    /// <param name="path">Folder path.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("bad owner!", "/tmp")]
    [Arguments(Owner, "")]
    [Arguments(Owner, "relative/folder")]
    [Arguments(Owner, "/tmp/a\nb")]
    [Arguments(Owner, @"\\server\share")]
    [Arguments(Owner, "//server/share")]
    [Arguments(Owner, "/tmp/a:b")]
    [Arguments(Owner, "/does/not/exist/prr")]
    public async Task DescribeLocalFolderProblem_BadFolders_AreRefused(string target, string path) =>
        await Assert.That(ReviewerSettingsValidator.DescribeLocalFolderProblem(target, path)).IsNotNull();

    /// <summary>Verifies an over-long path and too many folders are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_TooManyOrTooLongFolders_AreRefused()
    {
        await Assert.That(ReviewerSettingsValidator.DescribeLocalFolderProblem(Owner, $"/{new string('a', TooLongPath)}")).IsNotNull();
        await AssertRefused(ReviewerSettings.Default with { LocalLocations = [.. Enumerable.Repeat(new LocalRepoLocation(Owner, ExistingFolder), TooManyEntries)] });
    }

    /// <summary>Verifies every invalid agent setting is refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_BadAgentSettings_AreRefused()
    {
        await AssertRefusedAgent(AgentSettings.Default with { Kind = (AgentKind)UndefinedEnumValue });
        await AssertRefusedAgent(AgentSettings.Default with { Effort = (ReviewEffort)UndefinedEnumValue });
        await AssertRefusedAgent(AgentSettings.Default with { TimeoutMinutes = 0 });
        await AssertRefusedAgent(AgentSettings.Default with { TimeoutMinutes = TooLongTimeout });
        await AssertRefusedAgent(AgentSettings.Default with { Model = "--dangerously-skip-permissions" });
        await AssertRefusedAgent(AgentSettings.Default with { Model = "opus;rm" });
        await AssertRefusedAgent(AgentSettings.Default with { Model = new('a', TooLongName) });
        await AssertRefusedAgent(AgentSettings.Default with { Model = "sonnet,haiku" });
        await AssertRefusedAgent(AgentSettings.Default with { MaxBudgetUsd = decimal.Zero });
        await AssertRefusedAgent(AgentSettings.Default with { MaxBudgetUsd = HugeBudget });
        await AssertRefusedAgent(AgentSettings.Default with { ReviewInstructions = new('x', TooLongGuidance) });
        await AssertRefusedAgent(AgentSettings.Default with { ReviewInstructions = "bell\a" });
        await AssertRefusedAgent(AgentSettings.Default with { LocalModelProvider = "vllm" });
        await AssertRefusedAgent(AgentSettings.Default with { ExtraArguments = [.. Enumerable.Repeat("--verbose", TooManyOptions)] });
        await AssertRefusedAgent(AgentSettings.Default with { ExtraArguments = ["--a\n--b"] });
        await AssertRefusedAgent(AgentSettings.Default with { ExtraArguments = [null!] });
        await AssertRefusedAgent(AgentSettings.Default with { Container = AgentContainerSettings.Default with { Enabled = true, Image = "--privileged" } });
    }

    /// <summary>Verifies the agent program must be a bare name or a full path that exists, except inside a container.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_AgentProgram_IsChecked()
    {
        // A full path for whichever system runs the test, pointing at a program that does not exist.
        var missingProgram = Path.Combine(Path.GetTempPath(), $"prr-missing-{Guid.NewGuid():N}", "claude");
        var onHost = AgentSettings.Default with { ExecutablePath = Environment.ProcessPath };
        var inImage = AgentSettings.Default with { ExecutablePath = missingProgram, Container = AgentContainerSettings.Default with { Enabled = true } };

        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { Agent = onHost })).IsNull();
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { Agent = inImage })).IsNull();
        await AssertRefusedAgent(AgentSettings.Default with { ExecutablePath = missingProgram });
        await AssertRefusedAgent(AgentSettings.Default with { ExecutablePath = "-claude" });
        await AssertRefusedAgent(AgentSettings.Default with { ExecutablePath = "bin/claude" });
        await AssertRefusedAgent(AgentSettings.Default with { ExecutablePath = new('a', TooLongName) });
    }

    /// <summary>Verifies every invalid tunnel setting is refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_BadTunnelSettings_AreRefused()
    {
        await AssertRefusedTunnel(TunnelSettings.Default with { Provider = (TunnelKind)UndefinedEnumValue });
        await AssertRefusedTunnel(TunnelSettings.Default with { DevTunnelAuth = (DevTunnelAuthMode)UndefinedEnumValue });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "http://reviews.example.com" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "https://user:pass@reviews.example.com" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "https://reviews.example.com/?next=evil" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "https://reviews.example.com/#x" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "javascript:alert(1)" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "ftp://reviews.example.com" });
        await AssertRefusedTunnel(TunnelSettings.Default with { NgrokDomain = "wss://reviews.ngrok.app" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "https://a b.example.com" });
        await AssertRefusedTunnel(TunnelSettings.Default with { PublicBaseUrl = "https://example.com\n" });
        await AssertRefusedTunnel(TunnelSettings.Default with { NgrokDomain = "http://127.0.0.1" });
        await AssertRefusedTunnel(TunnelSettings.Default with { NgrokOAuthProvider = "myspace" });
        await AssertRefusedTunnel(TunnelSettings.Default with { DevTunnelOrganization = "-org" });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareTunnelToken = "token; rm" });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareTunnelToken = new('a', TooLongToken) });
        await AssertRefusedTunnel(TunnelSettings.Default with { NgrokAuthToken = "abc+def" });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = ["not-an-email"] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = ["-x@example.com"] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = ["Dev <dev@example.com>"] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = ["a\r@example.com"] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = [" "] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = [.. Enumerable.Repeat("a@example.com", TooManyEntries)] });
    }

    /// <summary>Verifies missing list entries and a bad local folder inside saved settings are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_NullEntriesAndBadFolder_AreRefused()
    {
        await AssertRefused(ReviewerSettings.Default with { AllowedOwners = [null!] });
        await AssertRefused(ReviewerSettings.Default with { LocalLocations = [new(Owner, "relative")] });
        await AssertRefused(ReviewerSettings.Default with { LocalLocations = [new(null!, ExistingFolder)] });
        await AssertRefusedTunnel(TunnelSettings.Default with { CloudflareAllowedEmails = [null!] });
    }

    /// <summary>Verifies IPv4 and IPv6 addresses are accepted as public URLs.</summary>
    /// <param name="url">URL.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("https://203.0.113.5")]
    [Arguments("https://[2001:db8::1]:8443")]
    public async Task DescribeProblem_IpAddressPublicUrl_IsAllowed(string url) =>
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { PublicBaseUrl = url } })).IsNull();

    /// <summary>Verifies plain http is allowed for this computer only, for testing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeProblem_LoopbackHttpPublicUrl_IsAllowed() =>
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { PublicBaseUrl = "http://127.0.0.1:5181" } })).IsNull();

    /// <summary>Verifies <see cref="ReviewerSettingsValidator.Validate"/> throws with the problem, and the supported ngrok providers are listed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_Problem_Throws()
    {
        await Assert.That(static () => ReviewerSettingsValidator.Validate(ReviewerSettings.Default with { AllowedOwners = ["-rf"] })).Throws<ArgumentException>();
        await Assert.That(ReviewerSettingsValidator.SupportedNgrokOAuthProviders).Contains("github");
    }

    /// <summary>Asserts <paramref name="settings"/> is refused.</summary>
    /// <param name="settings">Settings.</param>
    /// <returns>A task representing the asynchronous assertion.</returns>
    private static async Task AssertRefused(ReviewerSettings settings) =>
        await Assert.That(ReviewerSettingsValidator.DescribeProblem(settings)).IsNotNull();

    /// <summary>Asserts settings with <paramref name="agent"/> are refused.</summary>
    /// <param name="agent">Agent settings.</param>
    /// <returns>A task representing the asynchronous assertion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task AssertRefusedAgent(AgentSettings agent) => AssertRefused(ReviewerSettings.Default with { Agent = agent });

    /// <summary>Asserts settings with <paramref name="tunnel"/> are refused.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    /// <returns>A task representing the asynchronous assertion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task AssertRefusedTunnel(TunnelSettings tunnel) => AssertRefused(ReviewerSettings.Default with { Tunnel = tunnel });
}
