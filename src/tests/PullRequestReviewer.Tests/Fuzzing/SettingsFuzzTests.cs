// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for the checks on every setting a user can type in the Admin page.</summary>
[DebuggerDisplay("SettingsFuzzTests")]
public sealed class SettingsFuzzTests
{
    /// <summary>Container name used when building a run.</summary>
    private const string ContainerName = "prr-fuzz";

    /// <summary>Options every container run must keep.</summary>
    private static readonly string[] LockdownOptions = ["--read-only", "--cap-drop", "--security-opt", "--pids-limit", "--memory"];

    /// <summary>Gets text, or nothing at all.</summary>
    private static Gen<string?> OptionalText { get; } = FuzzInputs.Text.Null();

    /// <summary>Gets container settings with any text in each field.</summary>
    private static Gen<AgentContainerSettings> AnyContainer { get; } = Gen.Select(
        FuzzInputs.Text,
        FuzzInputs.Text,
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        static (engine, image, network, proxy, home, runtime) => AgentContainerSettings.Default with
        {
            Enabled = true,
            Engine = engine,
            Image = image,
            Network = network,
            HttpsProxy = proxy,
            HomeVolume = home,
            Runtime = runtime,
        });

    /// <summary>Gets agent settings with any text in each field.</summary>
    private static Gen<AgentSettings> AnyAgent { get; } = Gen.Select(
        Gen.OneOf(Gen.Const(AgentContainerSettings.Default), AnyContainer),
        OptionalText,
        OptionalText,
        OptionalText,
        FuzzInputs.Text.Array[0, 3],
        OptionalText,
        static (container, model, fallback, instructions, extra, localProvider) => AgentSettings.Default with
        {
            Container = container,
            Model = model,
            FallbackModel = fallback,
            ReviewInstructions = instructions,
            ExtraArguments = extra,
            LocalModelProvider = localProvider,
        });

    /// <summary>Gets tunnel settings with any text in each field.</summary>
    private static Gen<TunnelSettings> AnyTunnel { get; } = Gen.Select(
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        OptionalText,
        static (url, domain, ngrokToken, cloudflareToken, organization, oauth) => ReviewerSettings.Default.Tunnel with
        {
            PublicBaseUrl = url,
            NgrokDomain = domain,
            NgrokAuthToken = ngrokToken,
            CloudflareTunnelToken = cloudflareToken,
            DevTunnelOrganization = organization,
            NgrokOAuthProvider = oauth,
        });

    /// <summary>Gets whole settings with any text in the typed fields.</summary>
    private static Gen<ReviewerSettings> AnySettings { get; } = Gen.Select(
        AnyAgent,
        AnyTunnel,
        FuzzInputs.Text.Array[0, 3],
        FuzzInputs.Text.Array[0, 2],
        OptionalText,
        Gen.Select(FuzzInputs.Text, FuzzInputs.Text, static (target, path) => new LocalRepoLocation(target, path)).Array[0, 2],
        static (agent, tunnel, owners, repositories, token, locations) => ReviewerSettings.Default with
        {
            Agent = agent,
            Tunnel = tunnel,
            AllowedOwners = owners,
            AllowedRepositories = repositories,
            GitHubToken = token,
            LocalLocations = locations,
        });

    /// <summary>Verifies saving refuses settings exactly when a problem is described, never with any other error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Validate_AnySettings_RefusesExactlyDescribedProblems() =>
        await Assert.That(static () => AnySettings.Sample(static settings =>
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
        await Assert.That(static () => AnySettings.Sample(static settings =>
        {
            if (ReviewerSettingsValidator.DescribeProblem(settings) is not null || settings.Agent.Container is not { } container)
            {
                return true;
            }

            var run = AgentContainerCommand.Build(new("claude", ["-p"]), container, Path.GetTempPath(), ContainerName, new Dictionary<string, string?>());
            return HasLockdown(run.Arguments) && !HasControlCharacter(run.FileName) && !HasControlCharacter(run.Arguments);
        })).ThrowsNothing();

    /// <summary>Verifies the container check throws only argument errors, and accepts exactly what the settings check accepts.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ContainerValidate_AnyContainer_AgreesWithSettingsCheck() =>
        await Assert.That(static () => AnyContainer.Sample(static container =>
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
        await Assert.That(static () => FuzzInputs.Text.Array[0, 4].Sample(static arguments =>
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
        await Assert.That(static () => AnySettings.Sample(static settings =>
        {
            var json = JsonSerializer.Serialize(settings, ReviewerSettingsJsonContext.Default.ReviewerSettings);
            var read = JsonSerializer.Deserialize(json, ReviewerSettingsJsonContext.Default.ReviewerSettings);
            return read is not null && JsonSerializer.Serialize(read, ReviewerSettingsJsonContext.Default.ReviewerSettings) == json;
        })).ThrowsNothing();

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
