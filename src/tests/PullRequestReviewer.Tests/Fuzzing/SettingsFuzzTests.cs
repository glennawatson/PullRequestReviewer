// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for the checks on every setting a user can type in the Admin page.</summary>
[DebuggerDisplay("SettingsFuzzTests")]
public sealed class SettingsFuzzTests
{
    /// <summary>Container name used when building a run.</summary>
    private const string ContainerName = "prr-fuzz";

    /// <summary>Weight of any text against a locked-looking argument.</summary>
    private const int TextWeight = 2;

    /// <summary>Host variable names: forwarded secrets, locale, engine settings and secrets that must never be passed on.</summary>
    private static readonly string[] HostVariableNames =
    [
        "ANTHROPIC_API_KEY", "anthropic_base_url", "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY", "LANG", "LC_ALL", "TZ", "PATH", "HOME", "DOCKER_HOST",
        "XDG_RUNTIME_DIR", "GITHUB_TOKEN", "GH_TOKEN", "AWS_SECRET_ACCESS_KEY", "SSH_AUTH_SOCK",
    ];

    /// <summary>Extra arguments that do, or nearly, name an option the review lockdown fixes.</summary>
    private static readonly string[] LockedLookingArguments =
        ["--permission-mode", " --PERMISSION-MODE ", "--allowedTools=Bash", "--allowedTools", "--dangerously-skip-permissions", "--permission-modes", "--model"];

    /// <summary>Host variables no agent container or container CLI ever needs.</summary>
    private static readonly string[] PrivateVariableNames = ["GITHUB_TOKEN", "GH_TOKEN", "AWS_SECRET_ACCESS_KEY", "SSH_AUTH_SOCK"];

    /// <summary>Options every container run must keep.</summary>
    private static readonly string[] LockdownOptions = ["--read-only", "--cap-drop", "--security-opt", "--pids-limit", "--memory"];

    /// <summary>Gets a host environment where every set value is a distinct secret.</summary>
    private static Gen<Dictionary<string, string?>> HostEnvironment { get; } =
        Gen.Select(Gen.OneOf(HostVariableNames), Gen.OneOf(Gen.Const((string?)null), Gen.Const((string?)string.Empty), Gen.String.AlphaNumeric.Select(static s => (string?)$"s3cr3t-{s}")))
            .Array[0, 8]
            .Select(static pairs =>
            {
                var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var (name, value) in pairs)
                {
                    environment[name] = value;
                }

                return environment;
            });

    /// <summary>Verifies saving refuses settings exactly when a problem is described, never with any other error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_AnySettings_RefusesExactlyDescribedProblems() =>
        await Assert.That(static () => FuzzInputs.Settings.Sample(static settings =>
        {
            var problem = ReviewerSettingsValidator.DescribeProblem(settings);
            try
            {
                ReviewerSettingsValidator.Validate(settings);
                return problem is null;
            }
            catch (ArgumentException ex)
            {
                return problem is not null && ex.Message.StartsWith(problem, StringComparison.Ordinal);
            }
        })).ThrowsNothing();

    /// <summary>
    /// Verifies settings that pass the checks always build a locked-down container run with no line breaks or other control
    /// characters in any argument, so a typed value can never add an option or a second command.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AcceptedSettings_BuildLockedDownContainerRun() =>
        await Assert.That(static () => Gen.Select(FuzzInputs.Settings, HostEnvironment).Sample(static (settings, environment) =>
        {
            // The app only builds a container run, and the validator only checks container options, when the container is on.
            if (ReviewerSettingsValidator.DescribeProblem(settings) is not null || settings.Agent.Container is not { Enabled: true } container)
            {
                return true;
            }

            var run = AgentContainerCommand.Build(new("claude", ["-p"]), container, Path.GetTempPath(), ContainerName, environment);
            return HasLockdown(run.Arguments)
                && !HasControlCharacter(run.FileName)
                && !HasControlCharacter(run.Arguments)
                && KeepsSecretsOffCommandLine(run, environment);
        })).ThrowsNothing();

    /// <summary>Verifies the container check throws only argument errors, and accepts exactly what the settings check accepts.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ContainerValidate_AnyContainer_AgreesWithSettingsCheck() =>
        await Assert.That(static () => FuzzInputs.Container.Select(static c => c with { Enabled = true }).Sample(static container =>
        {
            var settings = ReviewerSettings.Default with { Agent = AgentSettings.Default with { Container = container } };
            bool containerAccepted;
            try
            {
                AgentContainerCommand.Validate(container);
                containerAccepted = true;
            }
            catch (ArgumentException)
            {
                containerAccepted = false;
            }

            return containerAccepted || ReviewerSettingsValidator.DescribeProblem(settings) is not null;
        })).ThrowsNothing();

    /// <summary>Verifies an accepted local path is a full local path with no control characters and no share, device or stray colon.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribePathProblem_AcceptedPath_IsFullLocalPath() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static path =>
        {
            if (ReviewerSettingsValidator.DescribePathProblem(path, "Path") is not null)
            {
                return true;
            }

            var trimmed = path.Trim();
            return Path.IsPathFullyQualified(trimmed)
                && !ReviewerSettingsValidator.HasControlCharacter(trimmed)
                && !trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                && !trimmed.StartsWith("//", StringComparison.Ordinal)
                && !AgentContainerCommand.StripDrivePrefix(trimmed, OperatingSystem.IsWindows()).Contains(':', StringComparison.Ordinal);
        })).ThrowsNothing();

    /// <summary>Verifies extra agent arguments never let through an option that loosens the review lockdown.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RequireSafe_AnyArguments_NeverPassesLockedOption() =>
        await Assert.That(static () => Gen.Frequency((TextWeight, FuzzInputs.Text), (1, Gen.OneOf(LockedLookingArguments))).Array[0, 4].Sample(static arguments =>
        {
            string[] locked = ["--permission-mode", "--allowedTools"];
            try
            {
                foreach (var value in AgentArgumentGuard.RequireSafe(arguments, locked))
                {
                    if (value.StartsWith("--dangerously", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(value, locked[0], StringComparison.OrdinalIgnoreCase)
                        || value.StartsWith($"{locked[1]}=", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (ArgumentException)
            {
                return true;
            }
        })).ThrowsNothing();

    /// <summary>Verifies settings that pass the checks are written and read back unchanged.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AcceptedSettings_RoundTripThroughJson() =>
        await Assert.That(static () => FuzzInputs.Settings.Sample(static settings =>
        {
            var json = JsonSerializer.Serialize(settings, ReviewerSettingsJsonContext.Default.ReviewerSettings);
            var read = JsonSerializer.Deserialize(json, ReviewerSettingsJsonContext.Default.ReviewerSettings);
            return read is not null && JsonSerializer.Serialize(read, ReviewerSettingsJsonContext.Default.ReviewerSettings) == json;
        })).ThrowsNothing();

    /// <summary>Checks no host value reaches the command line, and only the container CLI's own variables and forwarded ones reach its environment.</summary>
    /// <param name="run">Built container run.</param>
    /// <param name="environment">Host environment.</param>
    /// <returns><see langword="true"/> when secrets stay off the command line.</returns>
    private static bool KeepsSecretsOffCommandLine(ProcessSpec run, Dictionary<string, string?> environment)
    {
        foreach (var (name, value) in environment)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            foreach (var argument in run.Arguments)
            {
                if (argument.Contains(value, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        foreach (var name in PrivateVariableNames)
        {
            if (run.Environment?.ContainsKey(name) == true || ListContains(run.Arguments, name))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether a list holds an exact value.</summary>
    /// <param name="items">Items.</param>
    /// <param name="value">Value to find.</param>
    /// <returns><see langword="true"/> when found.</returns>
    private static bool ListContains(IReadOnlyList<string> items, string value)
    {
        foreach (var item in items)
        {
            if (string.Equals(item, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks that every lockdown option is present.</summary>
    /// <param name="arguments">Container run arguments.</param>
    /// <returns><see langword="true"/> when all are present.</returns>
    private static bool HasLockdown(IReadOnlyList<string> arguments)
    {
        foreach (var option in LockdownOptions)
        {
            var found = false;
            foreach (var argument in arguments)
            {
                found |= argument == option;
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether any argument holds a control character.</summary>
    /// <param name="arguments">Arguments.</param>
    /// <returns><see langword="true"/> when one does.</returns>
    private static bool HasControlCharacter(IReadOnlyList<string> arguments)
    {
        foreach (var argument in arguments)
        {
            if (HasControlCharacter(argument))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="text"/> holds a control character.</summary>
    /// <param name="text">Text.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasControlCharacter(string text) => ReviewerSettingsValidator.HasControlCharacter(text);
}
