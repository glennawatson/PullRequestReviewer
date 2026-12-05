// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tests.Execution;

/// <summary>Tests for <see cref="CliProcessHelpers"/>.</summary>
[DebuggerDisplay("CliProcessHelpersTests")]
public sealed class CliProcessHelpersTests : IDisposable
{
    /// <summary>Program name placed in the temporary folder.</summary>
    private const string ToolName = "prr-tool";

    /// <summary>Default program name passed to the lookups.</summary>
    private const string DefaultTool = "claude";

    /// <summary>GitHub token variable that must never reach an agent.</summary>
    private const string GitHubTokenName = "GH_TOKEN";

    /// <summary>Temporary folder holding fake programs.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("prr-cli-").FullName;

    /// <summary>Initializes a new instance of the <see cref="CliProcessHelpersTests"/> class.</summary>
    public CliProcessHelpersTests()
    {
        File.WriteAllText(Path.Combine(_root, ToolName), string.Empty);
        File.WriteAllText(Path.Combine(_root, $"{ToolName}.exe"), string.Empty);
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Verifies PATH is searched with and without the Windows .exe suffix, and blank names or missing programs give nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindExecutable_SearchesPathPerPlatform()
    {
        var path = $" {Path.PathSeparator}{_root}";

        await Assert.That(CliProcessHelpers.FindExecutable(null, ToolName, path, isWindows: false)).IsEqualTo(Path.Combine(_root, ToolName));
        await Assert.That(CliProcessHelpers.FindExecutable(null, ToolName, path, isWindows: true)).IsEqualTo(Path.Combine(_root, $"{ToolName}.exe"));
        await Assert.That(CliProcessHelpers.FindExecutable($"{ToolName}.exe", "x", _root, isWindows: true)).IsNotNull();
        await Assert.That(CliProcessHelpers.FindExecutable(" ", " ", path, isWindows: false)).IsNull();
        await Assert.That(CliProcessHelpers.FindExecutable(null, "prr-missing-tool", null, isWindows: false)).IsNull();
        await Assert.That(CliProcessHelpers.FindExecutable(null, "prr-missing-tool", null, isWindows: true)).IsNull();
    }

    /// <summary>Verifies an explicit path is used only when the file exists.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindExecutable_ExplicitPath_MustExist()
    {
        var tool = Path.Combine(_root, ToolName);

        await Assert.That(CliProcessHelpers.FindExecutable($" {tool} ", DefaultTool)).IsEqualTo(tool);
        await Assert.That(CliProcessHelpers.FindExecutable(Path.Combine(_root, "missing"), DefaultTool)).IsNull();
        await Assert.That(CliProcessHelpers.ChooseCommand(" custom ", DefaultTool)).IsEqualTo("custom");
        await Assert.That(CliProcessHelpers.ChooseCommand(null, DefaultTool)).IsEqualTo(DefaultTool);
    }

    /// <summary>Verifies the common folders for each platform are listed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CommonBinaryFolders_PerPlatform()
    {
        await Assert.That(CliProcessHelpers.CommonBinaryFolders(isWindows: false)).Contains("/usr/local/bin");
        await Assert.That(CliProcessHelpers.CommonBinaryFolders(isWindows: true)[0]).EndsWith("Links");
    }

    /// <summary>Verifies the agent environment keeps only safe variables and the Git environment adds the token only when set.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildEnvironments_FilterAndAddToken()
    {
        var source = new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = "/bin", ["lc_all"] = "C", [GitHubTokenName] = "secret", ["AWS_SECRET"] = "x" };

        var agent = CliProcessHelpers.BuildAgentEnvironment(source);
        var withToken = CliProcessHelpers.BuildGitEnvironment(" tok ");
        var withoutToken = CliProcessHelpers.BuildGitEnvironment(null);

        await Assert.That(agent.ContainsKey("PATH")).IsTrue();
        await Assert.That(agent.ContainsKey("lc_all")).IsTrue();
        await Assert.That(agent.ContainsKey(GitHubTokenName)).IsFalse();
        await Assert.That(agent.ContainsKey("AWS_SECRET")).IsFalse();
        await Assert.That(withToken["GITHUB_TOKEN"]).IsEqualTo("tok");
        await Assert.That(withoutToken.ContainsKey(GitHubTokenName)).IsFalse();
        await Assert.That(CliProcessHelpers.ReadCurrentEnvironment()).IsNotEmpty();
    }

    /// <summary>Verifies option values that look like options or span lines are refused.</summary>
    /// <param name="value">Option value.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(" --evil")]
    [Arguments("a\nb")]
    [Arguments("a\rb")]
    public async Task RequireOptionValue_Unsafe_Throws(string value) =>
        await Assert.That(() => CliProcessHelpers.RequireOptionValue(value, "--model")).Throws<ArgumentException>();

    /// <summary>Verifies the tunnel address is found among other text, and docs links, bare prefixes and hosts without a dot are skipped.</summary>
    /// <param name="line">Log line.</param>
    /// <param name="expected">Expected address, or <see langword="null"/>.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, null)]
    [Arguments("  ", null)]
    [Arguments("no address here", null)]
    [Arguments("visit https:// now", null)]
    [Arguments("local https://localhost:8080 only", null)]
    [Arguments("see https://aka.ms/x then \"https://a.example.com/\".", "https://a.example.com/")]
    [Arguments("<https://b.example.com>", "https://b.example.com/")]
    [Arguments("'https://c.example.com'\ttail", "https://c.example.com/")]
    [Arguments("https://d.example.com<br>", "https://d.example.com/")]
    [Arguments("at https://e.example.com/a?x=1&y=$2#top done", "https://e.example.com/a?x=1&y=$2#top")]
    [Arguments("docs https://ngrok.com/docs, https://tailscale.com/kb, https://learn.microsoft.com, https://www.cloudflare.com/website-terms", null)]
    public async Task TryExtractHttpsUri_FindsTunnelAddress(string? line, string? expected) =>
        await Assert.That(CliProcessHelpers.TryExtractHttpsUri(line)?.ToString()).IsEqualTo(expected);
}
