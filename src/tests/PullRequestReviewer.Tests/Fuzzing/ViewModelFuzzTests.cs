// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using CsCheck;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that drive the page view models the way any sequence of clicks and typing could.</summary>
/// <remarks>The pages await every command without a catch, so a command that throws would end the user's connection.</remarks>
[DebuggerDisplay("ViewModelFuzzTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class ViewModelFuzzTests
{
    /// <summary>Sequences tried. Each one starts the whole app, so keep this modest.</summary>
    private const long Sequences = 60;

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 30;

    /// <summary>Most live log lines the review studio keeps.</summary>
    private const int MaxLiveLogLines = 600;

    /// <summary>Pull request number a collaborator types.</summary>
    private const int TypedPullNumber = 77;

    /// <summary>Highest pick used to choose a property, command or list item.</summary>
    private const int MaxPick = 1_000;

    /// <summary>Weight of a command step against a typing step.</summary>
    private const int CommandWeight = 3;

    /// <summary>Lines of output in a busy run: past what the admin page keeps of the tunnel and audit logs, and past what the review page shows.</summary>
    private const int BusyLines = 700;

    /// <summary>Weight of a realistic typed value against random text.</summary>
    private const int RealisticWeight = 2;

    /// <summary>Weight of a known requester against a generated one.</summary>
    private const int KnownWeight = 4;

    /// <summary>What a started tunnel prints, so sharing opens at once instead of waiting for an address.</summary>
    private static readonly string[] TunnelLines = ["INF |  https://demo.trycloudflare.com  |", "https://demo.ngrok.app", "Connect via browser: https://demo.devtunnels.ms"];

    /// <summary>The tunnel addresses followed by more log lines than the admin page keeps.</summary>
    private static readonly string[] BusyTunnelLines = BuildBusyTunnelLines();

    /// <summary>Longest wait for the typeahead, well past its quiet period.</summary>
    private static readonly TimeSpan SettleWait = TimeSpan.FromMilliseconds(400);

    /// <summary>Saved network and proxy pairs, with the sandbox network choice each must show.</summary>
    private static readonly (string? Network, string? Proxy, SandboxNetworkMode Expected)[] SavedNetworks =
    [
        (null, null, SandboxNetworkMode.FullInternet), (" ", null, SandboxNetworkMode.FullInternet), (null, "http://proxy.example:3128", SandboxNetworkMode.Custom),
        ("none", null, SandboxNetworkMode.None), (" NONE ", " ", SandboxNetworkMode.None), ("none", "http://prr-egress:3128", SandboxNetworkMode.Custom),
        ("prr-agents", "http://prr-egress:3128", SandboxNetworkMode.AllowList), ("prr-agents", null, SandboxNetworkMode.Custom), ("bridge", null, SandboxNetworkMode.Custom),
    ];

    /// <summary>Longest wait for a background refresh to report a failure.</summary>
    private static readonly TimeSpan RefreshWait = TimeSpan.FromSeconds(10);

    /// <summary>How often the refresh message is checked.</summary>
    private static readonly TimeSpan RefreshPoll = TimeSpan.FromMilliseconds(20);

    /// <summary>Properties the pages bind to input fields with <c>@bind</c>; the rest are written only by the view models.</summary>
    private static readonly HashSet<string> BoundProperties =
    [
        with(StringComparer.Ordinal),
        "AllowGuestPrivateRepositories", "CloudflareAllowedEmailsText", "CloudflareTunnelToken", "ContainerEnabled", "Cpus", "DevTunnelAuthMode",
        "DevTunnelOrganization", "DevTunnelUseGitHubLogin", "Effort", "Engine", "ExecutablePath", "ExtraArgumentsText", "FallbackModel", "GitHubToken",
        "HomeVolume", "Image", "InviteDays", "InviteLabel", "Kind", "LocalModelProvider", "ManualPullNumber", "MaxBudgetUsd", "MaxProcesses",
        "MemoryMegabytes", "Model", "Network", "NetworkMode", "NewLocationPath", "NewLocationTarget", "NewOwner", "NewRepository", "NgrokAuthToken", "NgrokDomain",
        "NgrokOAuthProvider", "Proxy", "PublicBaseUrl", "PullPolicy", "ReviewInstructions", "Runtime", "SearchQuery", "TimeoutMinutes", "TmpMegabytes",
        "TunnelKind",
    ];

    /// <summary>Requesters the review studio is shown to.</summary>
    private static readonly ReviewRequester[] Requesters =
    [
        ReviewRequester.Owner,
        ReviewRequester.Guest("inv-alice", "alice"),
        ReviewRequester.Guest("inv-bob", "bob"),
    ];

    /// <summary>Admin commands, each choosing its argument from what the page lists by a generated pick.</summary>
    private static readonly Func<AdminViewModel, int, Task>[] AdminCommands =
    [
        static async (vm, _) => await vm.AddOwnerCommand.Execute(),
        static async (vm, i) => await vm.RemoveOwnerCommand.Execute(Choose(vm.AllowedOwners, i) ?? vm.NewOwner),
        static async (vm, _) => await vm.AddRepositoryCommand.Execute(),
        static async (vm, i) => await vm.RemoveRepositoryCommand.Execute(Choose(vm.AllowedRepositories, i) ?? vm.NewRepository),
        static async (vm, _) => await vm.AddLocationCommand.Execute(),
        static async (vm, i) => await vm.RemoveLocationCommand.Execute(Choose(vm.LocalLocations, i) ?? new(vm.NewLocationTarget, vm.NewLocationPath)),
        static async (vm, _) => await vm.SaveSettingsCommand.Execute(),
        static async (vm, _) => await vm.AuthorizeProviderCommand.Execute(),
        static async (vm, _) => await vm.StartSharingCommand.Execute(),
        static async (vm, _) => await vm.StopSharingCommand.Execute(),
        static async (vm, _) => await vm.MintInviteCommand.Execute(),
        static async (vm, i) => await vm.RevokeInviteCommand.Execute(Choose(vm.Invites, i)?.Id ?? "inv-unknown"),
        static async (vm, _) => await vm.RevokeAllInvitesCommand.Execute(),
        static async (vm, i) =>
        {
            vm.NewOwner = Typed(nameof(vm.NewOwner), i);
            await vm.AddOwnerCommand.Execute();
        },
        static async (vm, i) =>
        {
            vm.NewRepository = Typed(nameof(vm.NewRepository), i);
            await vm.AddRepositoryCommand.Execute();
        },
        static async (vm, i) =>
        {
            vm.NewLocationTarget = Typed(nameof(vm.NewLocationTarget), i);
            vm.NewLocationPath = Typed(nameof(vm.NewLocationPath), i / RealisticWeight);
            await vm.AddLocationCommand.Execute();
        },
    ];

    /// <summary>Helper methods the admin page calls while rendering.</summary>
    private static readonly Action<AdminViewModel, int>[] AdminMethods =
    [
        static (vm, _) => vm.BuildSettingsSnapshot(),
        static (vm, _) => vm.BuildSetupSteps(),
        static (vm, _) => vm.DescribeAgentStep(),
        static (vm, _) => vm.Agent.Build(),
        static (vm, _) => vm.Agent.DescribeProblem(),
        static (vm, _) => vm.Agent.BuildCommandPreview(),
        static (vm, i) => ToggleOption(vm.Agent, i),
        static (vm, _) => vm.Agent.Load(vm.Agent.Build()),
    ];

    /// <summary>Review studio commands, each choosing its argument from what the page lists by a generated pick.</summary>
    private static readonly Func<ReviewStudioViewModel, int, Task>[] StudioCommands =
    [
        static async (vm, _) => await vm.SyncRepositoriesCommand.Execute(),
        SelectRepositoryAsync,
        SelectPullRequestAsync,
        static async (vm, _) => await vm.StartReviewCommand.Execute(),
        static async (vm, i) => await vm.CancelReviewCommand.Execute(Choose(vm.Runs, i)?.Id ?? "run-unknown"),
        SelectRunAsync,
    ];

    /// <summary>What else happens around the review page: reading the target, waiting for the typeahead, and the owner changing settings.</summary>
    private static readonly Func<ReviewStudioViewModel, ReviewerSettingsStore, int, Task>[] StudioActions =
    [
        static (vm, _, _) => ReadTargetAsync(vm),
        static (vm, _, _) => SettleAsync(vm),
        static async (_, store, _) => await store.SaveAsync(store.Current with { GitHubToken = "revoked" }, CancellationToken.None),
        static async (_, store, _) => await store.SaveAsync(store.Current with { GitHubToken = "tok" }, CancellationToken.None),
        static async (_, store, _) => await store.SaveAsync(store.Current with { AllowGuestPrivateRepositories = !store.Current.AllowGuestPrivateRepositories }, CancellationToken.None),
        static (vm, _, i) => SignInAsAsync(vm, Requesters[i % Requesters.Length]),
    ];

    /// <summary>
    /// Values a person would type into the text fields, mixed with random text so the paths that accept input are
    /// reached as well as the ones that refuse it.
    /// </summary>
    private static readonly Dictionary<string, string[]> RealisticText = new(StringComparer.Ordinal)
    {
        ["NewOwner"] = ["reactiveui", "glennawatson", "ReactiveUI", "not valid"],
        ["NewRepository"] = ["reactiveui/ReactiveUI", "reactiveui/splat.core_x", "reactiveui/ReactiveUI/extra", "bad owner/repo"],
        ["NewLocationTarget"] = ["reactiveui", "reactiveui/ReactiveUI", "glennawatson"],
        ["NewLocationPath"] = [Path.GetTempPath(), AppContext.BaseDirectory, "/no/such/folder", "relative/path"],
        ["Network"] = ["none", "bridge", "prr-agents", string.Empty],
        ["Proxy"] = ["http://prr-egress:3128", "http://proxy.example:3128", string.Empty],
        ["Runtime"] = ["runsc", "krun", "kata", "io.containerd.custom.v1", string.Empty],
        ["SearchQuery"] = ["reactive", "ReactiveUI", "reactiveui/ReactiveUI#77", "https://github.com/reactiveui/ReactiveUI/pull/77", "Secret", string.Empty],
        ["ManualPullNumber"] = ["77", "12", " 5 ", "0", "-1", string.Empty],
    };

    /// <summary>Exceptions a direct method call may refuse with.</summary>
    private static readonly Type[] Refusals = [typeof(ArgumentException), typeof(InvalidOperationException), typeof(FormatException)];

    /// <summary>What one step does.</summary>
    private enum StepKind
    {
        /// <summary>Type a value into a property.</summary>
        Set = 0,

        /// <summary>Run a command.</summary>
        Command = 1,

        /// <summary>Call a helper method the page uses.</summary>
        Method = 2,
    }

    /// <summary>Verifies no sequence of edits and clicks on the admin page makes a command throw.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AdminViewModel_AnySequence_CommandsNeverThrow(CancellationToken cancellationToken)
    {
        var admin = SettableProperties(typeof(AdminViewModel));
        var agent = SettableProperties(typeof(AgentSetupViewModel));
        PropertyInfo[] properties = [.. admin, .. agent];
        var steps = StepGen(properties).Array[1, MaxSteps];
        await CheckRefreshRefusalShownAsync(cancellationToken);
        await CheckLoadedNetworkModesAsync(cancellationToken);
        await Gen.Select(steps, Gen.Bool).SampleAsync(
            async (sequence, busy) =>
            {
                await using var harness = await WebAppHarness.StartAsync(busy ? BusyTunnelLines : TunnelLines, cancellationToken);
                using var scope = harness.Services.CreateScope();
                var vm = scope.ServiceProvider.GetRequiredService<AdminViewModel>();
                if (busy)
                {
                    RecordBusyAudit(harness.AuditLog);
                    vm.LocalLocations = [new("reactiveui", Path.GetTempPath()), new("reactiveui/ReactiveUI", Path.GetTempPath())];
                }

                foreach (var step in sequence)
                {
                    var target = step.Pick < admin.Length ? (object)vm : vm.Agent;
                    await ApplyAdminAsync(vm, target, properties, step);
                    CheckPreview(vm.Agent);
                }

                // Closing the page and the scope both dispose the view model.
                vm.Dispose();
                vm.Dispose();
            },
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Verifies no sequence on the review page makes a command throw or shows a run to someone who cannot see it.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReviewStudioViewModel_AnySequence_CommandsNeverThrowAndRunsStayPrivate(CancellationToken cancellationToken)
    {
        var properties = SettableProperties(typeof(ReviewStudioViewModel));
        var requester = Gen.Frequency((KnownWeight, Gen.OneOf(Requesters)), (1, FuzzValues.For(typeof(ReviewRequester)).Select(static r => r as ReviewRequester ?? ReviewRequester.Owner)));
        var steps = StepGen(properties).Array[1, MaxSteps];
        await CheckLiveLogCappedAsync(cancellationToken);
        await CheckRefusedStartShownAsync(cancellationToken);
        await Gen.Select(requester, steps, Gen.Bool).SampleAsync(
            async (who, sequence, busy) =>
            {
                await using var harness = await WebAppHarness.StartAsync(TunnelLines, cancellationToken);
                harness.Cli.ExtraAgentLines = busy ? BusyLines : 0;
                using var scope = harness.Services.CreateScope();
                var vm = scope.ServiceProvider.GetRequiredService<ReviewStudioViewModel>();
                var store = scope.ServiceProvider.GetRequiredService<ReviewerSettingsStore>();

                // The owner has normally synced before anyone opens the page, and only the owner can sync.
                _ = await harness.Services.GetRequiredService<RepositoryIndex>().SyncAsync(cancellationToken);
                vm.Requester = who;
                foreach (var step in sequence)
                {
                    await ApplyStudioAsync(vm, store, properties, step);
                    CheckStudio(vm, store.Current);
                }

                vm.Dispose();
                vm.Dispose();
            },
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Builds the step generator for a set of properties.</summary>
    /// <param name="properties">Properties a step may set.</param>
    /// <returns>The generator.</returns>
    private static Gen<Step> StepGen(PropertyInfo[] properties)
    {
        var set = Gen.Int[0, properties.Length - 1].SelectMany(i => ValueFor(properties[i]).Select(v => new Step(StepKind.Set, i, v)));
        var other = Gen.Select(Gen.OneOf(StepKind.Command, StepKind.Method), Gen.Int[0, MaxPick], static (kind, pick) => new Step(kind, pick, Value: null));
        return Gen.Frequency((CommandWeight, other), (1, set));
    }

    /// <summary>Gets the generator of values for a property, leaving out <see langword="null"/> where the property does not allow it.</summary>
    /// <param name="property">Property to fill.</param>
    /// <returns>The generator.</returns>
    private static Gen<object?> ValueFor(PropertyInfo property)
    {
        var values = RealisticText.TryGetValue(property.Name, out var realistic)
            ? Gen.Frequency((RealisticWeight, Gen.OneOf(realistic).Select(static s => (object?)s)), (1, FuzzValues.For(property.PropertyType)))
            : FuzzValues.For(property.PropertyType);
        var nullable = new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable;
        return nullable || property.PropertyType.IsValueType ? values : values.Where(static v => v is not null);
    }

    /// <summary>Lists the properties the pages bind to input fields, whose values can be generated.</summary>
    /// <param name="type">View model type.</param>
    /// <returns>The properties.</returns>
    private static PropertyInfo[] SettableProperties(Type type)
    {
        var found = new List<PropertyInfo>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is { IsPublic: true } && BoundProperties.Contains(property.Name) && FuzzValues.CanCreate(property.PropertyType))
            {
                found.Add(property);
            }
        }

        return [.. found];
    }

    /// <summary>Applies one step to the admin view model.</summary>
    /// <param name="vm">Admin view model.</param>
    /// <param name="target">Object a set step writes to.</param>
    /// <param name="properties">Settable properties.</param>
    /// <param name="step">Step to apply.</param>
    /// <returns>A task that completes when the step has run.</returns>
    private static async Task ApplyAdminAsync(AdminViewModel vm, object target, PropertyInfo[] properties, Step step)
    {
        switch (step.Kind)
        {
            case StepKind.Set:
            {
                properties[step.Pick].SetValue(target, step.Value);
                break;
            }

            case StepKind.Command:
            {
                await AdminCommands[step.Pick % AdminCommands.Length](vm, step.Pick / AdminCommands.Length);
                break;
            }

            default:
            {
                CallRefusingCleanly(() => AdminMethods[step.Pick % AdminMethods.Length](vm, step.Pick / AdminMethods.Length));
                break;
            }
        }
    }

    /// <summary>Applies one step to the review studio view model.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="store">Settings store the owner changes on the admin page.</param>
    /// <param name="properties">Settable properties.</param>
    /// <param name="step">Step to apply.</param>
    /// <returns>A task that completes when the step has run.</returns>
    private static async Task ApplyStudioAsync(ReviewStudioViewModel vm, ReviewerSettingsStore store, PropertyInfo[] properties, Step step)
    {
        switch (step.Kind)
        {
            case StepKind.Set:
            {
                properties[step.Pick].SetValue(vm, step.Value);
                break;
            }

            case StepKind.Command:
            {
                await StudioCommands[step.Pick % StudioCommands.Length](vm, step.Pick / StudioCommands.Length);
                break;
            }

            default:
            {
                await StudioActions[step.Pick % StudioActions.Length](vm, store, step.Pick / StudioActions.Length);
                break;
            }
        }
    }

    /// <summary>
    /// Selects a review that printed more lines than the page keeps, checks only the newest are kept, and checks a
    /// collaborator signing in loses the selection.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the log has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the page keeps more lines than its limit, or a collaborator keeps the owner's run selected.</exception>
    private static async Task CheckLiveLogCappedAsync(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(TunnelLines, cancellationToken);
        harness.Cli.ExtraAgentLines = BusyLines;
        using var scope = harness.Services.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<ReviewStudioViewModel>();
        vm.Requester = ReviewRequester.Owner;
        var run = harness.Services.GetRequiredService<PullRequestReviewDispatcher>().Dispatch(new("reactiveui", "ReactiveUI", 1), ReviewRequester.Owner);
        await run.Completion.WaitAsync(cancellationToken);
        _ = await vm.SelectRunCommand.Execute(run);
        if (vm.LiveLogLines.Count > MaxLiveLogLines)
        {
            throw new InvalidDataException($"The page kept {vm.LiveLogLines.Count} log lines");
        }

        // A collaborator signing in on the same page must lose the owner's selection.
        vm.Requester = Requesters[1];
        if (vm.SelectedRun is not null)
        {
            throw new InvalidDataException($"{vm.Requester.Label} kept the owner's run selected");
        }
    }

    /// <summary>Removes one of two owners, loads each saved network and proxy pair and checks the network choice shown, then a loosening extra argument.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when every pair has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when removing an owner drops the wrong ones, a pair shows the wrong choice, or a loosening argument still has a preview.</exception>
    private static async Task CheckLoadedNetworkModesAsync(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(TunnelLines, cancellationToken);
        using var scope = harness.Services.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<AdminViewModel>();
        var agent = admin.Agent;

        // Removing one of several owners keeps the rest, whatever case it is typed in.
        admin.AllowedOwners = [FuzzInputs.OwnerName, "glennawatson"];
        _ = await admin.RemoveOwnerCommand.Execute("ReactiveUI");
        if (admin.AllowedOwners is not [var kept] || kept != "glennawatson")
        {
            throw new InvalidDataException($"Removing one owner left {string.Join(", ", admin.AllowedOwners)}");
        }

        foreach (var (network, proxy, expected) in SavedNetworks)
        {
            agent.Load(ReviewerSettings.Default.Agent with { Container = AgentContainerSettings.Default with { Network = network, HttpsProxy = proxy } });
            if (agent.NetworkMode != expected)
            {
                throw new InvalidDataException($"Network {network} with proxy {proxy} showed {agent.NetworkMode}, not {expected}");
            }
        }

        // An extra argument that loosens the lockdown has no command to preview, only a problem to show.
        agent.Load(ReviewerSettings.Default.Agent with { ExtraArguments = ["--dangerously-skip-permissions"] });
        if (agent.BuildCommandPreview() is not null || agent.DescribeProblem() is null)
        {
            throw new InvalidDataException("A loosening extra argument still showed a command preview");
        }
    }

    /// <summary>Has a collaborator start a second review while the first still runs, and checks the refusal is shown.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the refusal has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the typed pull number is not used, the second review starts, or no error is shown.</exception>
    private static async Task CheckRefusedStartShownAsync(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(TunnelLines, cancellationToken);
        using var scope = harness.Services.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<ReviewStudioViewModel>();
        var index = harness.Services.GetRequiredService<RepositoryIndex>();
        _ = await index.SyncAsync(cancellationToken);
        harness.Cli.AgentGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        vm.Requester = Requesters[1];
        _ = await vm.SelectRepositoryCommand.Execute(index.Current[0]);

        // A typed pull number is used when no listed pull request is picked.
        vm.SelectedPullRequest = null;
        vm.ManualPullNumber = " 77 ";
        if (vm.ResolveSelectedTarget() is not { PullNumber: TypedPullNumber })
        {
            throw new InvalidDataException($"The typed pull number gave {vm.ResolveSelectedTarget()}");
        }

        var first = await vm.StartReviewCommand.Execute();
        var second = await vm.StartReviewCommand.Execute();
        if (first is null || second is not null || !vm.IsError)
        {
            throw new InvalidDataException($"A second review while one runs gave {second?.Id ?? "nothing"} with status {vm.StatusMessage}");
        }
    }

    /// <summary>Saves a token GitHub refuses and checks the owner is told the repository list could not be refreshed.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the message has been seen.</returns>
    /// <exception cref="InvalidDataException">Thrown when the refusal is never shown.</exception>
    private static async Task CheckRefreshRefusalShownAsync(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(TunnelLines, cancellationToken);
        using var scope = harness.Services.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<AdminViewModel>();
        vm.GitHubToken = "refused-token";
        _ = await vm.SaveSettingsCommand.Execute();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(RefreshWait);
        using var timer = new PeriodicTimer(RefreshPoll);
        while (!(vm.IsError && vm.StatusMessage?.StartsWith("Saved settings, but", StringComparison.Ordinal) == true))
        {
            if (limit.IsCancellationRequested || !await timer.WaitForNextTickAsync(CancellationToken.None))
            {
                throw new InvalidDataException($"A refused refresh was never shown; status was {vm.StatusMessage}");
            }
        }
    }

    /// <summary>Checks the command preview is missing only when the agent settings have a problem to show instead.</summary>
    /// <param name="agent">Agent setup view model.</param>
    /// <exception cref="InvalidDataException">Thrown when the preview is missing with no problem to explain why.</exception>
    private static void CheckPreview(AgentSetupViewModel agent)
    {
        if (agent.BuildCommandPreview() is null && agent.DescribeProblem() is null)
        {
            throw new InvalidDataException("The command preview is missing, but no problem is shown");
        }
    }

    /// <summary>Checks the review studio only shows runs and repositories the requester may see.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="settings">Current settings.</param>
    /// <exception cref="InvalidDataException">Thrown when a run or private repository is shown to someone who cannot see it.</exception>
    private static void CheckStudio(ReviewStudioViewModel vm, ReviewerSettings settings)
    {
        var who = vm.Requester;
        CheckRepositories(vm, settings);
        foreach (var run in vm.Runs)
        {
            if (!who.IsOwner && run.RequesterId != who.Id)
            {
                throw new InvalidDataException($"{who.Label} can see run {run.Id} by {run.RequesterId}");
            }
        }

        if (vm.SelectedRun is { } selected && !who.IsOwner && selected.RequesterId != who.Id)
        {
            throw new InvalidDataException($"{who.Label} has run {selected.Id} by {selected.RequesterId} selected");
        }
    }

    /// <summary>Turns one of the agent's extra options on or off.</summary>
    /// <param name="agent">Agent setup view model.</param>
    /// <param name="pick">Which option.</param>
    private static void ToggleOption(AgentSetupViewModel agent, int pick)
    {
        var option = Choose(agent.AvailableOptions, pick) ?? new AgentExtraOption("--fuzz", "Fuzz");
        agent.SetOption(option, !agent.IsOptionOn(option));
    }

    /// <summary>Selects a listed repository, when there is one.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="pick">Which repository.</param>
    /// <returns>A task that completes when the command has finished.</returns>
    private static async Task SelectRepositoryAsync(ReviewStudioViewModel vm, int pick)
    {
        if (vm.MatchingRepositories.Count == 0)
        {
            await SettleAsync(vm);
        }

        if (Choose(vm.MatchingRepositories, pick) is { } repository)
        {
            _ = await vm.SelectRepositoryCommand.Execute(repository);
        }
    }

    /// <summary>Selects a listed pull request, when there is one.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="pick">Which pull request.</param>
    /// <returns>A task that completes when the command has finished.</returns>
    private static async Task SelectPullRequestAsync(ReviewStudioViewModel vm, int pick)
    {
        if (Choose(vm.OpenPullRequests, pick) is { } pull)
        {
            _ = await vm.SelectPullRequestCommand.Execute(pull);
        }
    }

    /// <summary>Selects a listed run, when there is one.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="pick">Which run.</param>
    /// <returns>A task that completes when the command has finished.</returns>
    private static async Task SelectRunAsync(ReviewStudioViewModel vm, int pick)
    {
        if (Choose(vm.Runs, pick) is { } run)
        {
            _ = await vm.SelectRunCommand.Execute(run);
        }
    }

    /// <summary>Waits, up to a bound, for the typeahead to publish matching repositories after its quiet period.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <returns>A task that completes when the list changed or the wait ran out.</returns>
    private static async Task SettleAsync(ReviewStudioViewModel vm)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler onChanged = (_, e) =>
        {
            if (e.PropertyName == nameof(ReviewStudioViewModel.MatchingRepositories))
            {
                _ = changed.TrySetResult();
            }
        };

        vm.PropertyChanged += onChanged;
        try
        {
            await changed.Task.WaitAsync(SettleWait);
        }
        catch (TimeoutException)
        {
            // Nothing new matched since the last change, so the list stays as it is.
        }
        finally
        {
            vm.PropertyChanged -= onChanged;
        }
    }

    /// <summary>Builds the tunnel addresses followed by many heartbeat lines.</summary>
    /// <returns>The lines.</returns>
    private static string[] BuildBusyTunnelLines()
    {
        var lines = new List<string>(TunnelLines.Length + BusyLines);
        lines.AddRange(TunnelLines);
        for (var i = 0; i < BusyLines; i++)
        {
            lines.Add($"INF tunnel heartbeat {i}");
        }

        return [.. lines];
    }

    /// <summary>Fills the audit log past what the admin page keeps.</summary>
    /// <param name="auditLog">Audit log.</param>
    private static void RecordBusyAudit(SecurityAuditLog auditLog)
    {
        for (var i = 0; i < BusyLines; i++)
        {
            _ = auditLog.Record("fuzz", "fuzz.entry", AuditOutcomes.Info, "owner", "local", target: null, detail: null);
        }
    }

    /// <summary>Picks one of the realistic values for a text field.</summary>
    /// <param name="property">Property name.</param>
    /// <param name="pick">Which value.</param>
    /// <returns>The value.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Typed(string property, int pick) => RealisticText[property][pick % RealisticText[property].Length];

    /// <summary>Changes who the page is signed in as, as happens when a session ends or another person opens it.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="requester">New requester.</param>
    /// <returns>A completed task.</returns>
    private static Task SignInAsAsync(ReviewStudioViewModel vm, ReviewRequester requester)
    {
        vm.Requester = requester;
        return Task.CompletedTask;
    }

    /// <summary>Reads the target the page would review, as it does while rendering.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <returns>A completed task.</returns>
    private static Task ReadTargetAsync(ReviewStudioViewModel vm)
    {
        CallRefusingCleanly(() => _ = vm.ResolveSelectedTarget());
        return Task.CompletedTask;
    }

    /// <summary>Checks a collaborator sees no private repository unless the owner allows it.</summary>
    /// <param name="vm">Review studio view model.</param>
    /// <param name="settings">Current settings.</param>
    /// <exception cref="InvalidDataException">Thrown when a private repository is shown to a collaborator.</exception>
    private static void CheckRepositories(ReviewStudioViewModel vm, ReviewerSettings settings)
    {
        if (vm.Requester.IsOwner || settings.AllowGuestPrivateRepositories)
        {
            return;
        }

        foreach (var repository in vm.MatchingRepositories)
        {
            if (repository.IsPrivate)
            {
                throw new InvalidDataException($"{vm.Requester.Label} can see private repository {repository.FullName}");
            }
        }
    }

    /// <summary>Calls a method, allowing only the documented refusals.</summary>
    /// <param name="call">Call to make.</param>
    private static void CallRefusingCleanly(Action call)
    {
        try
        {
            call();
        }
        catch (Exception ex) when (Array.Exists(Refusals, t => t.IsInstanceOfType(ex)))
        {
            // A refusal of bad input is the documented outcome.
        }
    }

    /// <summary>Chooses an item from a list by a generated pick.</summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="items">Items to choose from.</param>
    /// <param name="pick">Generated pick.</param>
    /// <returns>The item, or <see langword="default"/> when the list is empty.</returns>
    private static T? Choose<T>(IReadOnlyList<T> items, int pick) => items.Count == 0 ? default : items[pick % items.Count];

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Pick">Which property, command or method, and which list item.</param>
    /// <param name="Value">Value for a set step.</param>
    [DebuggerDisplay("{Kind} {Pick}")]
    private sealed record Step(StepKind Kind, int Pick, object? Value);
}
