// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that drive the review dispatcher with random action sequences against a CLI that fails in random ways.</summary>
[DebuggerDisplay("DispatcherFuzzTests")]
public sealed class DispatcherFuzzTests
{
    /// <summary>Sequences tried. Each one runs real checkouts in a temporary folder, so keep this modest.</summary>
    private const long Sequences = 120;

    /// <summary>An agent kind no build defines.</summary>
    private const int UnknownAgentKind = 99;

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 14;

    /// <summary>Most reviews asked for in a small burst.</summary>
    private const int SmallBurst = 8;

    /// <summary>Fewest reviews in a large burst, past the per-collaborator daily limit.</summary>
    private const int LargeBurstMin = 20;

    /// <summary>Most reviews in a large burst, past the number of finished runs kept.</summary>
    private const int LargeBurstMax = 55;

    /// <summary>Weight of a small burst against a large one.</summary>
    private const int SmallBurstWeight = 8;

    /// <summary>Largest pick value, used to choose requesters, options and runs.</summary>
    private const int MaxPick = 64;

    /// <summary>Extra agent output lines per step count, so a large burst passes the 1024 lines a run replays.</summary>
    private const int ExtraLinesPerCount = 40;

    /// <summary>Longest one sequence may take to settle.</summary>
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Who can ask for a review: the owner and more collaborators than may run at once.</summary>
    private static readonly ReviewRequester[] Requesters =
    [
        ReviewRequester.Owner, ReviewRequester.Guest("inv-0", "alice"), ReviewRequester.Guest("inv-1", "bob"), ReviewRequester.Guest("inv-2", "carol"),
        ReviewRequester.Guest("inv-3", "dan"), ReviewRequester.Guest("inv-4", "erin"), ReviewRequester.Guest("inv-5", "frank"), ReviewRequester.Guest("inv-6", "grace"),
    ];

    /// <summary>Pull requests to ask about: allowed, other repositories and other owners.</summary>
    private static readonly PullRequestTarget[] Targets =
    [
        new("reactiveui", "ReactiveUI", 55), new("reactiveui", "Splat", 1), new("someone-else", "Repo", 2), new("ReactiveUI", "reactiveui", 3),
    ];

    /// <summary>Allowed pull requests the owner floods with reviews.</summary>
    private static readonly PullRequestTarget[] FloodTargets = [new("reactiveui", "ReactiveUI", 55), new("reactiveui", "Splat", 1)];

    /// <summary>Steps the scripted CLI can fail at, where empty means no failure.</summary>
    private static readonly string[] FailSteps =
    [
        string.Empty, string.Empty, string.Empty, "pr view", "clone", "checkout", "rev-parse", "diff", "reserved", "agent", "agent-cancel", "post",
    ];

    /// <summary>How each failing step ends a run, and words its message must contain.</summary>
    private static readonly Dictionary<string, (ReviewRunStatus Status, string Message)> StepOutcomes = new(StringComparer.Ordinal)
    {
        ["pr view"] = (ReviewRunStatus.Failed, "Could not find pull request"),
        ["clone"] = (ReviewRunStatus.Failed, "Failed to clone"),
        ["checkout"] = (ReviewRunStatus.Failed, "Failed to check out"),
        ["rev-parse"] = (ReviewRunStatus.Failed, "Could not read the checked-out"),
        ["diff"] = (ReviewRunStatus.Failed, "Failed to read the diff"),
        ["reserved"] = (ReviewRunStatus.Failed, "reserves for the diff"),
        ["agent-cancel"] = (ReviewRunStatus.Canceled, "Review"),
        ["post"] = (ReviewRunStatus.Failed, "GitHub rejected the review"),
    };

    /// <summary>Text an agent may write to its answer file: none, blank, or a review.</summary>
    private static readonly string?[] FileOutputs = [null, string.Empty, "  ", "Review from the answer file."];

    /// <summary>States <c>gh pr view</c> may report.</summary>
    private static readonly string[] PullRequestStates = ["OPEN", "OPEN", " OPEN ", "CLOSED", "MERGED", "open"];

    /// <summary>Every agent the settings can choose.</summary>
    private static readonly AgentKind[] AgentKinds = Enum.GetValues<AgentKind>();

    /// <summary>Container engines the scripted CLI plays, plus one it does not know.</summary>
    private static readonly string[] Engines = ["podman", "docker", "prr-no-such-engine"];

    /// <summary>Agent time limits in minutes, including one that ends a review at once.</summary>
    private static readonly int[] TimeoutMinutes = [AgentSettings.DefaultTimeoutMinutes, AgentSettings.DefaultTimeoutMinutes, 0];

    /// <summary>Exceptions the dispatcher uses to refuse a request.</summary>
    private static readonly Type[] Refusals =
    [
        typeof(UnauthorizedAccessException), typeof(ReviewLimitException), typeof(InvalidOperationException), typeof(ArgumentException), typeof(ObjectDisposedException),
    ];

    /// <summary>Changes to the scripted CLI, one of which a script step applies.</summary>
    private static readonly Action<ScriptedGitHubCli, Step>[] Rescripts =
    [
        static (cli, step) => cli.FailStep = FailSteps[step.Count % FailSteps.Length],
        static (cli, step) => cli.AgentOutput = step.Flag ? $"Found ghp_{step.Text}abcdefghijklmnopqrstuvwxyz0123456789" : step.Text,
        static (cli, step) => cli.AgentFileOutput = step.Flag ? null : step.Text,
        static (cli, step) => cli.RepositoryIsPrivate = step.Flag,
        static (cli, step) => cli.PullRequestState = step.Flag ? "OPEN" : step.Text,
        static (cli, step) => cli.PostedLink = step.Flag ? ScriptedGitHubCli.ReviewUrl : step.Text,
        static (cli, step) => cli.ExtraAgentLines = step.Count * ExtraLinesPerCount,
    ];

    /// <summary>What each kind of step does.</summary>
    private static readonly Dictionary<StepKind, Func<Step, SequenceState, CancellationToken, Task>> Actions = new()
    {
        [StepKind.Dispatch] = static (step, state, _) => Sync(() => TryDispatch(state, Targets[step.Count % Targets.Length], RequesterFor(step))),
        [StepKind.Burst] = BurstAsync,
        [StepKind.Cancel] = static (step, state, _) => Sync(() => Cancel(step, state)),
        [StepKind.Hold] = static (_, state, _) => Sync(() => state.Cli.AgentGate = state.Held.Task),
        [StepKind.Release] = static (_, state, _) => Sync(() => state.Held.TrySetResult()),
        [StepKind.Advance] = static (step, state, _) => Sync(() => state.Clock.Advance(TimeSpan.FromHours(step.Count))),
        [StepKind.Script] = static (step, state, _) => Sync(() => Rescripts[step.Pick % Rescripts.Length](state.Cli, step)),
        [StepKind.Save] = static (step, state, ct) => SaveAsync(state.Store, step, ct),
        [StepKind.CheckInstalled] = static (step, state, _) => Sync(() => state.Dispatcher.IsAgentInstalled(AgentKinds[step.Count % AgentKinds.Length], state.Store.Current.Agent)),
        [StepKind.Crowd] = static (_, state, _) => Sync(() => Crowd(state)),
        [StepKind.Flood] = FloodAsync,
        [StepKind.Dispose] = static (_, state, _) => Sync(() =>
        {
            state.Dispatcher.Dispose();
            state.Disposed.Value = true;
        }),
    };

    /// <summary>How the owner maps a local folder for the repository under review.</summary>
    private enum LocalMapping
    {
        /// <summary>No folder.</summary>
        None = 0,

        /// <summary>A folder for the repository itself.</summary>
        Repository = 1,

        /// <summary>A folder holding the owner's repositories.</summary>
        Owner = 2,

        /// <summary>A folder that does not exist.</summary>
        Missing = 3,
    }

    /// <summary>Which constructor builds the dispatcher.</summary>
    private enum Overload
    {
        /// <summary>Settings and process runner only.</summary>
        Short = 0,

        /// <summary>Adds the agents and clock.</summary>
        WithClock = 1,

        /// <summary>Adds the audit log too.</summary>
        Full = 2,
    }

    /// <summary>What one step of a sequence does.</summary>
    private enum StepKind
    {
        /// <summary>Ask for one review.</summary>
        Dispatch = 0,

        /// <summary>Ask for many reviews from one requester.</summary>
        Burst = 1,

        /// <summary>Cancel a run, as any requester.</summary>
        Cancel = 2,

        /// <summary>Hold new agent runs open.</summary>
        Hold = 3,

        /// <summary>Let held agent runs finish.</summary>
        Release = 4,

        /// <summary>Move the clock forward.</summary>
        Advance = 5,

        /// <summary>Change how the scripted CLI behaves.</summary>
        Script = 6,

        /// <summary>Save new settings.</summary>
        Save = 7,

        /// <summary>Check whether an agent is installed.</summary>
        CheckInstalled = 8,

        /// <summary>Shut the dispatcher down.</summary>
        Dispose = 9,

        /// <summary>Every requester asks at once while runs are held, past the number of collaborator runs allowed at once.</summary>
        Crowd = 10,

        /// <summary>The owner finishes more reviews than the dispatcher keeps.</summary>
        Flood = 11,
    }

    /// <summary>Verifies any sequence of requests, cancels and failures ends with every run finished, limits kept and each guest seeing only their own runs.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatcher_AnySequence_SettlesWithRunsIsolated(CancellationToken cancellationToken)
    {
        var steps = Gen.Select(
                Gen.Enum<StepKind>(),
                Gen.Frequency((SmallBurstWeight, Gen.Int[0, SmallBurst]), (1, Gen.Int[LargeBurstMin, LargeBurstMax])),
                Gen.Int[0, MaxPick],
                FuzzInputs.Text,
                Gen.Bool)
            .Select(static (kind, count, pick, text, flag) => new Step(kind, count, pick, text, flag))
            .Array[1, MaxSteps];

        // One collaborator asking all day, whatever the seed, so the daily limit is always reached.
        var floodSettings = ReviewerSettings.Default with { AllowedRepositories = ["reactiveui/ReactiveUI", "reactiveui/Splat"] };
        await RunSequenceAsync(floodSettings, [new(StepKind.Flood, 0, 0, string.Empty, true)], cancellationToken);
        await Gen.Select(FuzzInputs.Settings, steps).SampleAsync(
            async (settings, sequence) => await RunSequenceAsync(settings, sequence, cancellationToken),
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Verifies one review, with any scripted outcome, ends in the state that outcome calls for, and posts the right text when it succeeds.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispatch_AnyScriptedOutcome_EndsInTheMatchingState(CancellationToken cancellationToken)
    {
        // Mostly runs that get all the way through, so the posting and answer-file paths are reached as often as each failure.
        var failStep = Gen.Frequency((FailSteps.Length, Gen.Const(string.Empty)), (FailSteps.Length, Gen.OneOf(FailSteps)));
        var script = Gen.Select(failStep, Gen.OneOf(PullRequestStates), Gen.OneOf(FileOutputs), Gen.Bool)
            .Select(static (step, state, file, isPrivate) => new Script(step, state, file, isPrivate));
        var who = Gen.Select(Gen.Bool, Gen.Bool, Gen.Bool, Gen.Enum<AgentKind>(), Gen.Enum<Overload>(), Gen.Enum<LocalMapping>())
            .Select(static (guest, allowPrivate, container, kind, overload, local) => new Setup(guest, allowPrivate, container, kind, overload, local));

        // Every failure point once on an open, public pull request, so each is reached whatever the seed.
        foreach (var step in FailSteps)
        {
            await RunScriptedAsync(new(step, "OPEN", FileOutputs[0], IsPrivate: false), new(false, false, false, default, default, default), cancellationToken);
        }

        // Every shape of answer file once on a review that succeeds, so both the file and the fallback output are used.
        foreach (var file in FileOutputs)
        {
            await RunScriptedAsync(new(string.Empty, "OPEN", file, IsPrivate: false), new(false, false, false, default, default, default), cancellationToken);
        }

        await Gen.Select(script, who).SampleAsync(
            async (scripted, setup) => await RunScriptedAsync(scripted, setup, cancellationToken),
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Works out how a run with <paramref name="script"/> must end.</summary>
    /// <param name="script">Scripted CLI behaviour.</param>
    /// <param name="setup">Requester and settings.</param>
    /// <returns>The status and words the message must contain.</returns>
    private static (ReviewRunStatus Status, string Message) ExpectedOutcome(Script script, Setup setup)
    {
        if (setup.Guest && !setup.AllowPrivate && script.IsPrivate)
        {
            return (ReviewRunStatus.Failed, "Collaborators can only request reviews of public repositories");
        }

        if (script.FailStep != "pr view" && script.State.Trim() != "OPEN")
        {
            return (ReviewRunStatus.Failed, "is not open");
        }

        // The containerised agent is played by the container CLI, which only fails on agent-cancel.
        if (script.FailStep == "agent" && !setup.Container)
        {
            return (ReviewRunStatus.Failed, "exited with code");
        }

        return StepOutcomes.TryGetValue(script.FailStep, out var outcome) ? outcome : (ReviewRunStatus.Completed, string.Empty);
    }

    /// <summary>Runs one review with a scripted CLI and checks how it ended.</summary>
    /// <param name="script">Scripted CLI behaviour.</param>
    /// <param name="setup">Requester and settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when the run ended differently from the script.</exception>
    private static async Task RunScriptedAsync(Script script, Setup setup, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"prr-fuzz-{Guid.NewGuid():N}");
        var cli = new ScriptedGitHubCli { FailStep = script.FailStep, PullRequestState = script.State, AgentFileOutput = script.FileOutput, RepositoryIsPrivate = script.IsPrivate };
        var agent = ReviewerSettings.Default.Agent with { Kind = setup.Kind, Container = AgentContainerSettings.Default with { Enabled = setup.Container } };
        var settings = ReviewerSettings.Default with
        {
            AllowedOwners = [Targets[0].Owner],
            GitHubToken = "ghs_fuzz",
            AllowGuestPrivateRepositories = setup.AllowPrivate,
            Agent = agent,
            LocalLocations = MapLocally(folder, setup.Local),
        };
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        using var store = new ReviewerSettingsStore(settings, Path.Combine(folder, "settings.json"));
        using var dispatcher = setup.Overload switch
        {
            Overload.Short => new PullRequestReviewDispatcher(store, cli.CreateRunner()),
            Overload.WithClock => new PullRequestReviewDispatcher(store, cli.CreateRunner(), agents: null, TimeProvider.System),
            _ => new PullRequestReviewDispatcher(store, cli.CreateRunner(), agents: null, TimeProvider.System, auditLog),
        };
        try
        {
            var run = Ask(dispatcher, setup);
            await run.Completion.WaitAsync(SettleTimeout, cancellationToken);

            // An agent kind the dispatcher has no agent for is never reported as installed.
            var unknownInstalled = dispatcher.IsAgentInstalled((AgentKind)UnknownAgentKind, store.Current.Agent);
            if (unknownInstalled || !EndedAsScripted(run, cli, script, setup) || !BorrowsSafely(cli, setup))
            {
                throw new InvalidDataException($"{script} with {setup} ended {run.Status}: {run.ErrorMessage}; posted {cli.PostedBody}");
            }

            // A finished run can be closed more than once, by the page and by the dispatcher.
            run.Dispose();
            run.Dispose();
        }
        finally
        {
            GitCheckoutHelpers.DeleteDirectoryBestEffort(folder);
        }
    }

    /// <summary>Checks a finished run ended as its script calls for, and a completed one posted the agent's review.</summary>
    /// <param name="run">Finished run.</param>
    /// <param name="cli">Scripted CLI.</param>
    /// <param name="script">Scripted CLI behaviour.</param>
    /// <param name="setup">Requester and settings.</param>
    /// <returns><see langword="true"/> when the run ended as expected.</returns>
    private static bool EndedAsScripted(ReviewRun run, ScriptedGitHubCli cli, Script script, Setup setup)
    {
        var (status, message) = ExpectedOutcome(script, setup);
        if (run.Status != status || !(run.ErrorMessage ?? string.Empty).Contains(message, StringComparison.Ordinal))
        {
            return false;
        }

        // The containerised agent's answer file stays inside the container, so its review comes from standard output.
        var expectedBody = !setup.Container && !string.IsNullOrWhiteSpace(script.FileOutput) ? script.FileOutput : cli.AgentOutput;
        return status != ReviewRunStatus.Completed || (cli.PostedBody?.Contains(expectedBody, StringComparison.Ordinal) ?? false);
    }

    /// <summary>Runs a synchronous step as a completed task.</summary>
    /// <param name="action">Step body.</param>
    /// <returns>A completed task.</returns>
    private static Task Sync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <summary>Runs a synchronous step whose result is not needed.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="action">Step body.</param>
    /// <returns>A completed task.</returns>
    private static Task Sync<T>(Func<T> action)
    {
        _ = action();
        return Task.CompletedTask;
    }

    /// <summary>Gets the requester a step picks.</summary>
    /// <param name="step">Step.</param>
    /// <returns>The requester.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReviewRequester RequesterFor(Step step) => Requesters[step.Pick % Requesters.Length];

    /// <summary>Runs one sequence and checks the end state.</summary>
    /// <param name="settings">Starting settings.</param>
    /// <param name="sequence">Steps to run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown, naming the steps, when the end state breaks a rule.</exception>
    private static async Task RunSequenceAsync(ReviewerSettings settings, Step[] sequence, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"prr-fuzz-{Guid.NewGuid():N}");
        var cli = new ScriptedGitHubCli();
        var clock = new ManualTimeProvider(new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        using var auditLog = new SecurityAuditLog(clock);
        using var store = new ReviewerSettingsStore(WithAllowedOwner(settings), Path.Combine(folder, "settings.json"));
        var dispatcher = new PullRequestReviewDispatcher(store, cli.CreateRunner(), agents: null, clock, auditLog);
        var state = new SequenceState(dispatcher, cli, store, clock, [], new(TaskCreationOptions.RunContinuationsAsynchronously), new(false));
        try
        {
            foreach (var step in sequence)
            {
                await Actions[step.Kind](step, state, cancellationToken);
            }

            _ = state.Held.TrySetResult();
            cli.AgentGate = Task.CompletedTask;
            foreach (var run in state.Runs)
            {
                await run.Completion.WaitAsync(SettleTimeout, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            CheckEndState(dispatcher, state.Runs, state.Disposed.Value);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{ex.Message} with agent {settings.Agent} after steps: {string.Join(", ", (IEnumerable<Step>)sequence)}", ex);
        }
        finally
        {
            _ = state.Held.TrySetResult();
            dispatcher.Dispose();
            GitCheckoutHelpers.DeleteDirectoryBestEffort(folder);
        }
    }

    /// <summary>Creates the local folder the owner maps, when the setup maps one.</summary>
    /// <param name="folder">Case folder.</param>
    /// <param name="local">How the folder is mapped.</param>
    /// <returns>The mappings.</returns>
    private static List<LocalRepoLocation> MapLocally(string folder, LocalMapping local)
    {
        var owner = Path.Combine(folder, "local");
        var repository = Directory.CreateDirectory(Path.Combine(owner, Targets[0].Repository)).FullName;
        return local switch
        {
            LocalMapping.Repository => [new(Targets[0].RepoSlug, repository)],
            LocalMapping.Owner => [new(Targets[0].Owner, owner)],
            LocalMapping.Missing => [new(Targets[0].RepoSlug, Path.Combine(folder, "missing"))],
            _ => [],
        };
    }

    /// <summary>Checks a clone that borrows a mapped local folder always copies its objects, so it never depends on that folder.</summary>
    /// <param name="cli">Scripted CLI.</param>
    /// <param name="setup">Requester and settings.</param>
    /// <returns><see langword="true"/> when the clone borrowed only an existing mapped folder, and dissociated.</returns>
    private static bool BorrowsSafely(ScriptedGitHubCli cli, Setup setup)
    {
        if (cli.CloneArguments is not { } args)
        {
            return true;
        }

        var borrows = HasArgument(args, "--reference-if-able");
        var expected = setup.Local is LocalMapping.Repository or LocalMapping.Owner;
        return borrows == expected && borrows == HasArgument(args, "--dissociate");
    }

    /// <summary>Checks whether a command line holds an argument.</summary>
    /// <param name="args">Arguments.</param>
    /// <param name="value">Argument to find.</param>
    /// <returns><see langword="true"/> when present.</returns>
    private static bool HasArgument(IReadOnlyList<string> args, string value)
    {
        foreach (var arg in args)
        {
            if (string.Equals(arg, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Asks for the scripted review as the setup says, using the owner-only overload for the short constructor.</summary>
    /// <param name="dispatcher">Dispatcher under test.</param>
    /// <param name="setup">Requester and settings.</param>
    /// <returns>The run.</returns>
    private static ReviewRun Ask(PullRequestReviewDispatcher dispatcher, Setup setup)
    {
        if (setup.Guest)
        {
            return dispatcher.Dispatch(Targets[0], Requesters[1]);
        }

        return setup.Overload == Overload.Short ? dispatcher.Dispatch(Targets[0]) : dispatcher.Dispatch(Targets[0], Requesters[0]);
    }

    /// <summary>Holds agent runs open and asks for a review as every requester, so the collaborators fill every slot.</summary>
    /// <param name="state">Objects under test.</param>
    private static void Crowd(SequenceState state)
    {
        state.Cli.AgentGate = state.Held.Task;
        foreach (var requester in Requesters)
        {
            _ = TryDispatch(state, Targets[0], requester);
        }
    }

    /// <summary>
    /// Lets agent runs finish and has one requester finish more reviews than the dispatcher keeps: the owner, or a
    /// collaborator when the step's flag is set, who then runs into the daily limit.
    /// </summary>
    /// <param name="step">Step.</param>
    /// <param name="state">Objects under test.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when every review has finished.</returns>
    private static async Task FloodAsync(Step step, SequenceState state, CancellationToken cancellationToken)
    {
        // Runs an earlier step held open keep their slots until released, and new runs would queue behind them.
        _ = state.Held.TrySetResult();
        state.Cli.AgentGate = Task.CompletedTask;
        for (var i = 0; i < LargeBurstMax; i++)
        {
            if (TryDispatch(state, FloodTargets[step.Pick % FloodTargets.Length], Requesters[step.Flag ? 1 : 0]) is not { } run)
            {
                continue;
            }

            await run.Completion.WaitAsync(SettleTimeout, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            CheckFinished(run, state);
        }
    }

    /// <summary>Checks a review finished within the settle time, once no agent run was held open.</summary>
    /// <param name="run">Run.</param>
    /// <param name="state">Objects under test.</param>
    /// <exception cref="InvalidDataException">Thrown when the run is still going, which means it was never given a slot.</exception>
    private static void CheckFinished(ReviewRun run, SequenceState state)
    {
        if (run.Completion.IsCompleted)
        {
            return;
        }

        var active = 0;
        foreach (var other in state.Dispatcher.CurrentRuns)
        {
            active += other.IsActive ? 1 : 0;
        }

        var target = $"{run.Target.RepoSlug}#{run.Target.PullNumber}";
        throw new InvalidDataException($"{target} by {run.RequesterId} never finished: still {run.Status}, with {active} runs active");
    }

    /// <summary>Asks for many reviews from one requester, waiting for each when the step says so.</summary>
    /// <param name="step">Step.</param>
    /// <param name="state">Objects under test.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when every review has been asked for.</returns>
    private static async Task BurstAsync(Step step, SequenceState state, CancellationToken cancellationToken)
    {
        for (var i = 0; i < step.Count; i++)
        {
            var run = TryDispatch(state, Targets[0], RequesterFor(step));

            // Waiting while agent runs are held would only wait out the time limit.
            if (run is not null && step.Flag && state.Cli.AgentGate.IsCompleted)
            {
                await run.Completion.WaitAsync(SettleTimeout, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Cancels a run, or an unknown id, and checks a collaborator cannot cancel someone else's run.</summary>
    /// <param name="step">Step.</param>
    /// <param name="state">Objects under test.</param>
    /// <exception cref="InvalidDataException">Thrown when a collaborator canceled someone else's run.</exception>
    private static void Cancel(Step step, SequenceState state)
    {
        var requester = RequesterFor(step);
        var runId = state.Runs.Count == 0 || step.Flag ? step.Text : state.Runs[step.Count % state.Runs.Count].Id;
        var run = state.Runs.Find(r => r.Id == runId);
        bool canceled;
        try
        {
            canceled = state.Dispatcher.Cancel(runId, requester);
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
            // A blank run id, or a cancel after shutdown, is refused, which is the expected outcome.
            return;
        }

        if (canceled && run is not null && !requester.CanAccess(run))
        {
            throw new InvalidDataException($"{requester.Label} canceled someone else's run");
        }
    }

    /// <summary>Asks for a review, recording the run or accepting a clean refusal.</summary>
    /// <param name="state">Objects under test.</param>
    /// <param name="target">Pull request.</param>
    /// <param name="requester">Who is asking.</param>
    /// <returns>The run, or <see langword="null"/> when it was refused.</returns>
    private static ReviewRun? TryDispatch(SequenceState state, PullRequestTarget target, ReviewRequester requester)
    {
        try
        {
            var run = state.Dispatcher.Dispatch(target, requester);
            state.Runs.Add(run);
            return run;
        }
        catch (Exception ex) when (Array.Exists(Refusals, t => t.IsInstanceOfType(ex)))
        {
            return null;
        }
    }

    /// <summary>Saves changed settings, accepting a refusal of settings that do not pass the checks.</summary>
    /// <param name="store">Settings store.</param>
    /// <param name="step">Step with the new values.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the save has finished.</returns>
    private static async Task SaveAsync(ReviewerSettingsStore store, Step step, CancellationToken cancellationToken)
    {
        var current = store.Current;
        var agent = current.Agent with
        {
            Kind = AgentKinds[step.Count % AgentKinds.Length],
            Container = (current.Agent.Container ?? AgentContainerSettings.Default) with { Enabled = step.Flag, Engine = Engines[step.Pick % Engines.Length] },
            TimeoutMinutes = TimeoutMinutes[step.Pick % TimeoutMinutes.Length],
        };
        try
        {
            _ = await store.SaveAsync(current with { Agent = agent, AllowGuestPrivateRepositories = step.Flag }, cancellationToken);
        }
        catch (ArgumentException)
        {
            // Settings that fail the checks are refused, which is the expected outcome.
        }
    }

    /// <summary>Checks that every run has finished and that each requester sees only the runs they may see.</summary>
    /// <param name="dispatcher">Dispatcher under test.</param>
    /// <param name="runs">Runs started in the sequence.</param>
    /// <param name="disposed">Whether the sequence shut the dispatcher down, after which it no longer lists runs.</param>
    /// <exception cref="InvalidDataException">Thrown when an invariant does not hold.</exception>
    private static void CheckEndState(PullRequestReviewDispatcher dispatcher, List<ReviewRun> runs, bool disposed)
    {
        foreach (var run in runs)
        {
            // A disposed run reports itself as canceled, so check the work itself has ended too.
            if (run.IsActive || !run.Completion.IsCompleted)
            {
                throw new InvalidDataException($"Run {run.Id} is still {run.Status}, completion {run.Completion.Status}");
            }
        }

        if (disposed)
        {
            return;
        }

        foreach (var requester in Requesters)
        {
            foreach (var visible in PullRequestReviewDispatcher.FilterVisibleRuns(dispatcher.CurrentRuns, requester))
            {
                if (!requester.CanAccess(visible))
                {
                    throw new InvalidDataException($"{requester.Label} can see run {visible.Id} by {visible.RequesterId}");
                }
            }
        }
    }

    /// <summary>Makes sure the sequence can reach the allowed path by allowing the first target's owner.</summary>
    /// <param name="settings">Generated settings.</param>
    /// <returns>Settings that allow <c>reactiveui</c> and use a known token.</returns>
    private static ReviewerSettings WithAllowedOwner(ReviewerSettings settings) =>
        settings with { AllowedOwners = [.. settings.AllowedOwners, Targets[0].Owner], GitHubToken = "ghs_fuzz" };

    /// <summary>How the scripted CLI behaves for one review.</summary>
    /// <param name="FailStep">Step that fails, or empty for none.</param>
    /// <param name="State">State <c>gh pr view</c> reports.</param>
    /// <param name="FileOutput">Text the agent writes to its answer file.</param>
    /// <param name="IsPrivate">Whether the repository is private.</param>
    [DebuggerDisplay("{FailStep} {State}")]
    private sealed record Script(string FailStep, string State, string? FileOutput, bool IsPrivate);

    /// <summary>Who asks for the review and how the agent runs.</summary>
    /// <param name="Guest">Whether a collaborator asks.</param>
    /// <param name="AllowPrivate">Whether collaborators may review private repositories.</param>
    /// <param name="Container">Whether the agent runs in a container.</param>
    /// <param name="Kind">Which agent runs.</param>
    /// <param name="Overload">Which constructor builds the dispatcher.</param>
    /// <param name="Local">How a local folder is mapped for the repository.</param>
    [DebuggerDisplay("{Kind} Guest={Guest}")]
    private sealed record Setup(bool Guest, bool AllowPrivate, bool Container, AgentKind Kind, Overload Overload, LocalMapping Local);

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Count">A count or index.</param>
    /// <param name="Pick">Which requester or option.</param>
    /// <param name="Text">Free text.</param>
    /// <param name="Flag">A yes or no choice.</param>
    [DebuggerDisplay("{Kind} {Count} {Pick}")]
    private sealed record Step(StepKind Kind, int Count, int Pick, string Text, bool Flag);

    /// <summary>The objects one sequence works on.</summary>
    /// <param name="Dispatcher">Dispatcher under test.</param>
    /// <param name="Cli">Scripted CLI.</param>
    /// <param name="Store">Settings store.</param>
    /// <param name="Clock">Clock the dispatcher reads.</param>
    /// <param name="Runs">Runs started so far.</param>
    /// <param name="Held">Gate that holds agent runs open.</param>
    /// <param name="Disposed">Whether the sequence has shut the dispatcher down.</param>
    [DebuggerDisplay("Runs = {Runs.Count}")]
    private sealed record SequenceState(
        PullRequestReviewDispatcher Dispatcher,
        ScriptedGitHubCli Cli,
        ReviewerSettingsStore Store,
        ManualTimeProvider Clock,
        List<ReviewRun> Runs,
        TaskCompletionSource Held,
        StrongBox<bool> Disposed);
}
