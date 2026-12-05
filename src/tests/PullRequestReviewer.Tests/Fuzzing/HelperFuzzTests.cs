// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for the helpers that find programs, build a child process's environment and find the GitHub token.</summary>
[DebuggerDisplay("HelperFuzzTests")]
public sealed class HelperFuzzTests
{
    /// <summary>Owner of the repositories the helpers work on.</summary>
    private const string Owner = "reactiveui";

    /// <summary>Separator for text built from parts.</summary>
    private const string Space = " ";

    /// <summary>Characters after the <c>ghp_</c> prefix of a GitHub token.</summary>
    private const int TokenChars = 36;

    /// <summary>Longest owner guidance tried, well past its limit.</summary>
    private const int GuidanceMax = 9000;

    /// <summary>Most owner guidance the prompt keeps.</summary>
    private const int GuidanceLimit = 4000;

    /// <summary>Room for the heading the prompt puts around the owner's guidance.</summary>
    private const int GuidanceFraming = 400;

    /// <summary>Character the long guidance is padded with.</summary>
    private const char GuidanceFiller = (char)0x78;

    /// <summary>Most files in a generated checkout.</summary>
    private const int MaxTreeFiles = 6;

    /// <summary>Weight of a known value against any text.</summary>
    private const int KnownWeight = 3;

    /// <summary>Environment variables a host may hold: ones the agent needs, sign-in ones, and secrets it must never get.</summary>
    private static readonly string[] VariableNames =
    [
        "PATH", "HOME", "LANG", "LC_ALL", "lc_messages", "TZ", "ANTHROPIC_API_KEY", "anthropic_base_url", "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY",
        "HTTPS_PROXY", "GITHUB_TOKEN", "GH_TOKEN", "AWS_SECRET_ACCESS_KEY", "SSH_AUTH_SOCK", "NPM_TOKEN", "DOCKER_HOST",
    ];

    /// <summary>Repository names and the initials that find them.</summary>
    private static readonly Dictionary<string, string> InitialsByName = new(StringComparer.Ordinal)
    {
        ["DynamicData"] = "dd",
        ["ReactiveMarbles"] = "rm",
        ["PullRequestReviewer"] = "prr",
        ["akavache-sqlite"] = "as",
    };

    /// <summary>Variables no agent ever receives.</summary>
    private static readonly string[] PrivateNames = ["GITHUB_TOKEN", "GH_TOKEN", "AWS_SECRET_ACCESS_KEY", "SSH_AUTH_SOCK", "NPM_TOKEN"];

    /// <summary>Variables the agent environment always sets so no Git or GitHub prompt waits for input.</summary>
    private static readonly HashSet<string> PromptSwitches = ["GH_PROMPT_DISABLED", "GIT_TERMINAL_PROMPT", "GIT_LFS_SKIP_SMUDGE"];

    /// <summary>How the <c>gh auth token</c> call ends.</summary>
    private enum GhOutcome
    {
        /// <summary>It prints a token.</summary>
        Token = 0,

        /// <summary>It fails.</summary>
        Fails = 1,

        /// <summary>The program cannot be started.</summary>
        Throws = 2,
    }

    /// <summary>Verifies finding a program, as either platform would, returns only a full path to a file that exists.</summary>
    [Test]
    public void FindExecutable_AnyCommandAndPath_FindsOnlyExistingFiles()
    {
        var command = Gen.Frequency((KnownWeight, Gen.OneOf("sh", "ls", "/bin/sh", "./missing", "sh.exe", "no-such-program")), (1, FuzzInputs.Text));
        var path = Gen.Frequency((KnownWeight, Gen.OneOf((string?)null, string.Empty, "/bin", "/usr/bin:/bin", " :/bin: ")), (1, FuzzInputs.OptionalText));
        Gen.Select(command.Null(), command, path, Gen.Bool).Sample(static (explicitExecutable, defaultCommand, pathVariable, isWindows) =>
        {
            var found = CliProcessHelpers.FindExecutable(explicitExecutable, defaultCommand, pathVariable, isWindows);
            return found is null || (Path.IsPathFullyQualified(found) && File.Exists(found));
        });
    }

    /// <summary>Verifies an agent's environment keeps only host variables it is allowed plus the prompt switches, and never the GitHub token or other private secrets.</summary>
    [Test]
    public void BuildAgentEnvironment_AnyHostEnvironment_DropsPrivateSecrets()
    {
        var name = Gen.Frequency((KnownWeight, Gen.OneOf(VariableNames)), (1, FuzzInputs.Text));
        Gen.Select(name, FuzzInputs.OptionalText).Array[0, 10].Sample(static pairs =>
        {
            var source = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (name, value) in pairs)
            {
                source[name] = value;
            }

            var result = CliProcessHelpers.BuildAgentEnvironment(source);
            foreach (var secret in PrivateNames)
            {
                if (result.ContainsKey(secret))
                {
                    return false;
                }
            }

            foreach (var key in result.Keys)
            {
                if (!source.ContainsKey(key) && !PromptSwitches.Contains(key))
                {
                    return false;
                }
            }

            return true;
        });
    }

    /// <summary>Verifies the GitHub token comes from the settings, then the environment, then <c>gh auth token</c>, and finding it never throws.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task ResolveToken_AnySources_PicksTheFirstSetSource(CancellationToken cancellationToken) =>
        Gen.Select(FuzzInputs.OptionalText, FuzzInputs.OptionalText, FuzzInputs.OptionalText, Gen.Enum<GhOutcome>(), FuzzInputs.Text).SampleAsync(
            async (configured, primary, fallback, outcome, printed) =>
            {
                var runner = new FakeProcessRunner(
                    (_, _) => outcome switch
                    {
                        GhOutcome.Token => new ProcessResult(0, printed, string.Empty),
                        GhOutcome.Fails => new ProcessResult(1, string.Empty, "not signed in"),
                        _ => throw new InvalidOperationException("gh is not installed"),
                    },
                    []);
                var settings = ReviewerSettings.Default with { GitHubToken = configured };
                string? Read(string variable) => variable == "GH_TOKEN" ? primary : fallback;
                var resolved = await GitHubClientHelpers.ResolveTokenAsync(settings, runner, Read, cancellationToken);
                return string.Equals(resolved, Expected(configured, primary ?? fallback, outcome, printed), StringComparison.Ordinal);
            },
            threads: 1);

    /// <summary>Verifies a review that carries a private key, a one-time-password link or a GitHub token is never posted, wherever it sits in the text.</summary>
    [Test]
    public void BuildPostableBody_AnySecret_IsNeverPosted()
    {
        var token = Gen.Char.AlphaNumeric.Array[TokenChars].Select(static chars => $"ghp_{new string(chars)}");
        var secret = Gen.OneOf(Gen.Const(string.Join(Space, "-----BEGIN RSA", "PRIVATE", "KEY-----")), Gen.Const("otpauth://totp/GitHub:owner?secret=ABC"), token);
        Gen.Select(FuzzInputs.Text, secret, FuzzInputs.Text).Sample(static (before, hidden, after) =>
        {
            var text = $"{before} {hidden} {after}";
            try
            {
                _ = ReviewBodyGuard.BuildPostableBody(text, "owner", "Claude Code");
                return false;
            }
            catch (InvalidOperationException)
            {
                return ReviewBodyGuard.FindSecretMarker(text) is not null || hidden.StartsWith("ghp_", StringComparison.Ordinal);
            }
        });
    }

    /// <summary>Verifies the owner's review guidance, however long, adds at most its limit to the prompt and never removes the base instructions.</summary>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void BuildReviewPrompt_AnyGuidance_StaysWithinItsLimit() =>
        Gen.Select(Gen.Int[0, GuidanceMax], FuzzInputs.Text).Sample(static (length, text) =>
        {
            var guidance = $"{text}{new string(GuidanceFiller, length)}";
            var basePrompt = ReviewPromptHelpers.BuildReviewPrompt(Owner, "ReactiveUI", 1);
            var prompt = ReviewPromptHelpers.BuildReviewPrompt(Owner, "ReactiveUI", 1, guidance);
            return prompt.StartsWith(basePrompt, StringComparison.Ordinal) && prompt.Length - basePrompt.Length <= GuidanceLimit + GuidanceFraming;
        });

    /// <summary>Verifies typing the initials of a repository name finds it, and a search only ever returns listed repositories.</summary>
    [Test]
    public void Search_InitialsOrAnyText_FindsOnlyListedRepositories()
    {
        var repositories = new List<GitHubRepository>(InitialsByName.Count);
        foreach (var name in InitialsByName.Keys)
        {
            repositories.Add(new(name, $"{Owner}/{name}", new(Owner), null, IsPrivate: false, null, null, null));
        }

        var names = new string[InitialsByName.Count];
        InitialsByName.Keys.CopyTo(names, 0);
        Gen.Select(Gen.OneOf(names), FuzzInputs.Text, Gen.Bool).Sample(
            (name, text, byInitials) =>
            {
                var query = byInitials ? InitialsByName[name] : text;
                var found = RepositoryMatcher.Search(repositories, query);
                foreach (var repository in found)
                {
                    if (!repositories.Contains(repository))
                    {
                        return false;
                    }
                }

                return !byInitials || Lists(found, name);
            });
    }

    /// <summary>Verifies deleting a checkout never throws, even when part of it cannot be deleted, and removes everything it can.</summary>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void DeleteDirectoryBestEffort_AnyTree_NeverThrows() =>
        Gen.Select(Gen.Int[0, MaxTreeFiles], Gen.Bool, Gen.Bool).Sample(
            static (files, readOnly, locked) =>
            {
                var root = Directory.CreateTempSubdirectory("prr-delete-fuzz-").FullName;
                var inner = Directory.CreateDirectory(Path.Combine(root, "inner")).FullName;
                for (var i = 0; i < files; i++)
                {
                    var file = Path.Combine(int.IsEvenInteger(i) ? root : inner, $"f{i}.txt");
                    File.WriteAllText(file, "x");
                    File.SetAttributes(file, readOnly ? FileAttributes.ReadOnly : FileAttributes.Normal);
                }

                // A folder whose entries cannot be removed, as when another process or user owns them.
                var canLock = locked && files > 1 && !OperatingSystem.IsWindows();
                if (canLock && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(inner, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                }

                GitCheckoutHelpers.DeleteDirectoryBestEffort(root);
                var gone = !Directory.Exists(root);
                if (canLock && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(inner, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    Directory.Delete(root, recursive: true);
                }

                return canLock || gone;
            },
            threads: 1);

    /// <summary>Checks whether a search result holds a repository by name.</summary>
    /// <param name="found">Search result.</param>
    /// <param name="name">Repository name.</param>
    /// <returns><see langword="true"/> when listed.</returns>
    private static bool Lists(IReadOnlyList<GitHubRepository> found, string name)
    {
        foreach (var repository in found)
        {
            if (repository.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Works out the token the sources should give, in their order of preference.</summary>
    /// <param name="configured">Token in the settings.</param>
    /// <param name="environment">Token in the environment.</param>
    /// <param name="outcome">How <c>gh auth token</c> ends.</param>
    /// <param name="printed">What <c>gh auth token</c> prints.</param>
    /// <returns>The expected token.</returns>
    private static string Expected(string? configured, string? environment, GhOutcome outcome, string printed)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        if (!string.IsNullOrWhiteSpace(environment))
        {
            return environment.Trim();
        }

        return outcome == GhOutcome.Token ? printed.Trim() : string.Empty;
    }
}
