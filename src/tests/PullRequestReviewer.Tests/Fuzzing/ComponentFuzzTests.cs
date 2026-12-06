// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using Bunit.Rendering;
using CsCheck;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Components.Layout;
using PullRequestReviewer.Web.Components.Pages;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that render each page as any caller and fire any event at any element that handles one.</summary>
[DebuggerDisplay("ComponentFuzzTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class ComponentFuzzTests
{
    /// <summary>Sequences tried for each page. Each one starts the whole app, so keep this modest.</summary>
    private const long Sequences = 40;

    /// <summary>Most events in one sequence.</summary>
    private const int MaxSteps = 40;

    /// <summary>Highest pick used to choose an element, option or value.</summary>
    private const int MaxPick = 10_000;

    /// <summary>Tag name of a drop-down.</summary>
    private const string SelectTag = "SELECT";

    /// <summary>Most controls one sweep uses, in case each event adds more.</summary>
    private const int MaxSweep = 200;

    /// <summary>Polls in a row with no change that count as quiet.</summary>
    private const int QuietTicksNeeded = 4;

    /// <summary>One typed value in this many is random text rather than realistic text.</summary>
    private const int RandomTextEvery = 3;

    /// <summary>Text only the owner's admin panel shows.</summary>
    private const string OwnerPanelText = "Every change is written to the audit log";

    /// <summary>Part of a handler attribute before the event name, such as <c>onclick</c>.</summary>
    private const string EventNamePrefix = "blazor:";

    /// <summary>Attribute bUnit adds for each event handler.</summary>
    private const string HandlerPrefix = "blazor:on";

    /// <summary>What a started tunnel prints, so sharing opens at once instead of waiting for an address.</summary>
    private static readonly string[] TunnelLines = ["INF |  https://demo.trycloudflare.com  |", "https://demo.ngrok.app", "Connect via browser: https://demo.devtunnels.ms"];

    /// <summary>Pull request the seeded reviews look at.</summary>
    private static readonly PullRequestTarget SeedTarget = new("reactiveui", "ReactiveUI", 77);

    /// <summary>Every audit outcome, plus one the app never writes, so each badge style is drawn.</summary>
    private static readonly string[] AuditOutcomeNames = [AuditOutcomes.Success, AuditOutcomes.Denied, AuditOutcomes.Failure, AuditOutcomes.Info, "other"];

    /// <summary>Sandbox runtimes: the default, each one the page describes, and a custom one.</summary>
    private static readonly string?[] Runtimes = [null, "runsc", "krun", "kata", "io.containerd.custom.v1"];

    /// <summary>Sandbox networks and proxies: allowed sites only, none, full internet, and a custom one.</summary>
    private static readonly (string? Network, string? Proxy)[] Networks =
    [
        ("prr-agents", "http://prr-egress:3128"), ("none", null), (null, null), ("prr-net", "http://proxy.example:3128"),
    ];

    /// <summary>Text a person would type: pull request links, names, folders and numbers.</summary>
    private static readonly string[] TypedTexts =
    [
        "reactiveui/ReactiveUI#77", "https://github.com/reactiveui/ReactiveUI/pull/77", "reactive", "reactiveui", "reactiveui/ReactiveUI", "glennawatson",
        "/tmp", "77", "alice", "runsc", "prr-agents", "http://prr-egress:3128",
    ];

    /// <summary>Every tunnel provider.</summary>
    private static readonly TunnelKind[] TunnelKinds = Enum.GetValues<TunnelKind>();

    /// <summary>Every dev tunnel sign-in mode.</summary>
    private static readonly DevTunnelAuthMode[] DevTunnelAuthModes = Enum.GetValues<DevTunnelAuthMode>();

    /// <summary>How often between polls the page is read while waiting for it to go quiet.</summary>
    private static readonly TimeSpan QuietPoll = TimeSpan.FromMilliseconds(25);

    /// <summary>Longest wait for the page to go quiet.</summary>
    private static readonly TimeSpan QuietLimit = TimeSpan.FromMilliseconds(600);

    /// <summary>Numbers typed into number fields, around the limits the settings check.</summary>
    private static readonly string[] Numbers = ["0", "-1", "1", "5", "30", "64", "256", "1440", "1441", "0.25", "0.01", "10000", "10000.01", "65536", "2147483648", "abc", string.Empty];

    /// <summary>Who is looking at the page.</summary>
    private enum Caller
    {
        /// <summary>The local owner.</summary>
        Owner = 0,

        /// <summary>A signed-in collaborator.</summary>
        Guest = 1,

        /// <summary>A collaborator whose session ended.</summary>
        SignedOut = 2,

        /// <summary>No authentication state at all.</summary>
        None = 3,
    }

    /// <summary>Verifies any events on the home page never throw.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task Home_AnyEvents_NeverThrow(CancellationToken cancellationToken) =>
        RunAsync(static (context, caller) => context.Render<Home>(parameters => AddAuth(parameters, caller)), cancellationToken);

    /// <summary>Verifies any events on the admin page never throw, and the panel is never shown to anyone but the owner.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task Admin_AnyEvents_NeverThrowAndStayOwnerOnly(CancellationToken cancellationToken) =>
        RunAsync(static (context, caller) => context.Render<Admin>(parameters => AddAuth(parameters, caller)), cancellationToken);

    /// <summary>Verifies any events on the layout never throw.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task MainLayout_AnyEvents_NeverThrow(CancellationToken cancellationToken) =>
        RunAsync(
            static (context, caller) => context.Render<MainLayout>(parameters =>
            {
                _ = parameters.Add(static p => p.Body, "<p>Page body</p>");
                AddAuth(parameters, caller);
            }),
            cancellationToken);

    /// <summary>Renders a page for generated callers and fires generated events at it.</summary>
    /// <param name="render">Renders the page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunAsync(Func<BunitContext, Caller, IRenderedComponent<IComponent>> render, CancellationToken cancellationToken)
    {
        var steps = Gen.Select(Gen.Int[0, MaxPick], Gen.Int[0, MaxPick], FuzzInputs.Text, static (element, value, text) => new Step(element, value, text)).Array[1, MaxSteps];
        var seed = Gen.Select(Gen.Bool, Gen.Int[0, MaxPick], Gen.Bool, Gen.Bool, static (filled, pick, container, sharing) => new Seed(filled, pick, container, sharing));

        // The owner on a filled app sees every part of a page, so that case runs first whatever the seed.
        await RunCaseAsync(render, Caller.Owner, [new(0, 0, string.Empty)], new(Filled: true, Pick: 0, Container: true, Sharing: false), cancellationToken);
        await Gen.Select(Gen.Enum<Caller>(), steps, seed).SampleAsync(
            async (caller, sequence, start) => await RunCaseAsync(render, caller, sequence, start, cancellationToken),
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Renders a page for one caller and starting state, fires the steps at it, then uses every control once.</summary>
    /// <param name="render">Renders the page.</param>
    /// <param name="caller">Who is looking.</param>
    /// <param name="sequence">Events to fire.</param>
    /// <param name="start">Starting state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunCaseAsync(
        Func<BunitContext, Caller, IRenderedComponent<IComponent>> render,
        Caller caller,
        Step[] sequence,
        Seed start,
        CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(TunnelLines, cancellationToken);
        await SeedAsync(harness.App, start, cancellationToken);
        var cut = render(harness.Context, caller);
        foreach (var step in sequence)
        {
            await FireAsync(cut, step);
            CheckOwnerOnly(cut, caller);
        }

        // Let background updates such as the repository search land, then use every control once.
        await WaitUntilQuietAsync(cut, cancellationToken);
        await SweepAsync(cut, sequence[0], caller);
    }

    /// <summary>
    /// Fills the app before the page opens, when <paramref name="seed"/> says so: allowed repositories and a local folder,
    /// a synced index, a failed, a finished and a running review, sandbox options, and sharing.
    /// </summary>
    /// <param name="app">Running app.</param>
    /// <param name="seed">Starting state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the state is in place.</returns>
    private static async Task SeedAsync(WebAppHarness app, Seed seed, CancellationToken cancellationToken)
    {
        if (!seed.Filled)
        {
            return;
        }

        var store = app.Services.GetRequiredService<ReviewerSettingsStore>();
        var (network, proxy) = Networks[seed.Pick % Networks.Length];
        var container = AgentContainerSettings.Default with { Enabled = seed.Container, Runtime = Runtimes[seed.Pick / Networks.Length % Runtimes.Length], Network = network, HttpsProxy = proxy };
        var devTunnelAuth = (DevTunnelAuthMode)(seed.Pick % DevTunnelAuthModes.Length);
        var tunnel = store.Current.Tunnel with
        {
            Provider = TunnelKinds[seed.Pick / Runtimes.Length % TunnelKinds.Length],
            DevTunnelAuth = devTunnelAuth,
            DevTunnelOrganization = devTunnelAuth == DevTunnelAuthMode.OrganizationOAuth ? "reactiveui" : null,
        };
        var settings = store.Current with
        {
            AllowedRepositories = ["reactiveui/ReactiveUI"],
            LocalLocations = [new("reactiveui", Path.GetTempPath()), new("reactiveui/ReactiveUI", Path.GetTempPath())],
            Agent = store.Current.Agent with { Container = container },
            Tunnel = seed.Sharing ? store.Current.Tunnel : tunnel,
        };
        _ = app.InviteGate.MintInvite("alice", lifetime: null);
        _ = await store.SaveAsync(settings, cancellationToken);
        var auditLog = app.Services.GetRequiredService<SecurityAuditLog>();
        foreach (var outcome in AuditOutcomeNames)
        {
            _ = auditLog.Record("fuzz", "fuzz.seed", outcome, "owner", "local", target: null, detail: null);
        }

        _ = await app.Services.GetRequiredService<RepositoryIndex>().SyncAsync(cancellationToken);

        var dispatcher = app.Services.GetRequiredService<PullRequestReviewDispatcher>();
        app.Cli.FailStep = "post";
        await dispatcher.Dispatch(SeedTarget, ReviewRequester.Owner).Completion.WaitAsync(cancellationToken);
        app.Cli.FailStep = string.Empty;
        await dispatcher.Dispatch(SeedTarget, ReviewRequester.Owner).Completion.WaitAsync(cancellationToken);

        // This run stays open until the app shuts down and cancels it.
        app.Cli.AgentGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        _ = dispatcher.Dispatch(SeedTarget, ReviewRequester.Owner);

        if (seed.Sharing)
        {
            _ = await app.Services.GetRequiredService<TunnelHost>().StartAsync(kindOverride: null, cancellationToken);
        }
    }

    /// <summary>Waits, up to a bound, until the page has not changed for a short while.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the page is quiet or the wait ran out.</returns>
    private static async Task WaitUntilQuietAsync(IRenderedComponent<IComponent> cut, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(QuietLimit);
        using var timer = new PeriodicTimer(QuietPoll);
        var last = cut.Markup;
        var quietTicks = 0;
        while (quietTicks < QuietTicksNeeded && await timer.WaitForNextTickAsync(CancellationToken.None) && !limit.IsCancellationRequested)
        {
            var now = cut.Markup;
            quietTicks = string.Equals(now, last, StringComparison.Ordinal) ? quietTicks + 1 : 0;
            last = now;
        }
    }

    /// <summary>Fires one event at every control on the page in turn, reading the page again after each, as a person trying every button would.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <param name="step">Step whose value and text the controls receive.</param>
    /// <param name="caller">Who is looking.</param>
    /// <returns>A task that completes when every control has had an event.</returns>
    private static async Task SweepAsync(IRenderedComponent<IComponent> cut, Step step, Caller caller)
    {
        for (var i = 0; i < MaxSweep; i++)
        {
            // The page can redraw at any moment as background work finishes, so read the controls once per pass.
            var targets = ListTargets(cut);
            if (i >= targets.Count)
            {
                return;
            }

            var (target, name) = targets[i];
            if (target.TagName.Equals(SelectTag, StringComparison.OrdinalIgnoreCase))
            {
                await SweepOptionsAsync(cut, i, step, caller);
                continue;
            }

            await FireAsync(cut, step with { Element = i, Value = step.Value + i });
            CheckOwnerOnly(cut, caller);
        }
    }

    /// <summary>Chooses every option of one drop-down in turn, so each choice the page offers is shown at least once.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <param name="index">Which control the drop-down is.</param>
    /// <param name="step">Step whose text the other controls receive.</param>
    /// <param name="caller">Who is looking.</param>
    /// <returns>A task that completes when every option has been chosen.</returns>
    private static async Task SweepOptionsAsync(IRenderedComponent<IComponent> cut, int index, Step step, Caller caller)
    {
        var first = ListTargets(cut);
        var count = index < first.Count ? first[index].Element.QuerySelectorAll("option").Length : 0;
        for (var option = 0; option < count; option++)
        {
            var targets = ListTargets(cut);
            if (index >= targets.Count || !targets[index].Element.TagName.Equals(SelectTag, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await FireAsync(cut, step with { Element = index, Value = option });
            CheckOwnerOnly(cut, caller);
        }
    }

    /// <summary>Lists every element on the page with an event handler, and the event it handles.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <returns>The elements and events, in page order.</returns>
    private static List<(IElement Element, string Event)> ListTargets(IRenderedComponent<IComponent> cut)
    {
        var targets = new List<(IElement Element, string Event)>();
        foreach (var element in cut.FindAll("*"))
        {
            foreach (var attribute in element.Attributes)
            {
                if (attribute.Name.StartsWith(HandlerPrefix, StringComparison.Ordinal))
                {
                    targets.Add((element, attribute.Name[EventNamePrefix.Length..]));
                }
            }
        }

        return targets;
    }

    /// <summary>Fires one event at one element that handles events.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <param name="step">Generated step.</param>
    /// <returns>A task that completes when the handler has finished.</returns>
    private static async Task FireAsync(IRenderedComponent<IComponent> cut, Step step)
    {
        var targets = ListTargets(cut);
        if (targets.Count == 0)
        {
            return;
        }

        var (target, name) = targets[step.Element % targets.Count];
        try
        {
            await FireAsync(target, name, step);
        }
        catch (UnknownEventHandlerIdException)
        {
            // A background render replaced the handler after the page was read. A browser's event then goes to the
            // handler it saw, because Blazor keeps old handlers until the browser confirms the new render; bUnit does not.
        }
    }

    /// <summary>Fires one event at an element.</summary>
    /// <param name="target">Element.</param>
    /// <param name="name">Event name, such as <c>onclick</c>.</param>
    /// <param name="step">Generated step.</param>
    /// <returns>A task that completes when the handler has finished.</returns>
    private static async Task FireAsync(IElement target, string name, Step step)
    {
        switch (name)
        {
            case "onclick":
            {
                await target.ClickAsync(new());
                break;
            }

            case "onchange":
            {
                await target.ChangeAsync(new() { Value = ValueFor(target, step) });
                break;
            }

            case "oninput":
            {
                await target.InputAsync(new() { Value = ValueFor(target, step) });
                break;
            }

            default:
            {
                await target.TriggerEventAsync(name, EventArgs.Empty);
                break;
            }
        }
    }

    /// <summary>Picks a value an element of this kind could send.</summary>
    /// <param name="element">Element receiving the event.</param>
    /// <param name="step">Generated step.</param>
    /// <returns>The value.</returns>
    private static object ValueFor(IElement element, Step step)
    {
        if (string.Equals(element.GetAttribute("type"), "checkbox", StringComparison.OrdinalIgnoreCase))
        {
            return int.IsOddInteger(step.Value);
        }

        if (string.Equals(element.GetAttribute("type"), "number", StringComparison.OrdinalIgnoreCase))
        {
            return Numbers[step.Value % Numbers.Length];
        }

        if (element.TagName.Equals(SelectTag, StringComparison.OrdinalIgnoreCase))
        {
            var options = element.QuerySelectorAll("option");
            return options.Length == 0
                ? step.Text
                : options[step.Value % options.Length].GetAttribute("value") ?? step.Value.ToString(CultureInfo.InvariantCulture);
        }

        // Mostly text a person would type, such as a pull request link, so the paths that accept input run too.
        return step.Value % RandomTextEvery == 0 ? step.Text : TypedTexts[step.Value % TypedTexts.Length];
    }

    /// <summary>Checks only the owner ever sees the admin panel.</summary>
    /// <param name="cut">Rendered page.</param>
    /// <param name="caller">Who is looking.</param>
    /// <exception cref="InvalidDataException">Thrown when someone else sees the panel.</exception>
    private static void CheckOwnerOnly(IRenderedComponent<IComponent> cut, Caller caller)
    {
        if (caller != Caller.Owner && cut.Markup.Contains(OwnerPanelText, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The admin panel was shown to {caller}.");
        }
    }

    /// <summary>Adds the authentication state for a caller.</summary>
    /// <typeparam name="TComponent">Component type.</typeparam>
    /// <param name="parameters">Parameter builder.</param>
    /// <param name="caller">Who is looking.</param>
    private static void AddAuth<TComponent>(ComponentParameterCollectionBuilder<TComponent> parameters, Caller caller)
        where TComponent : IComponent
    {
        var state = caller switch
        {
            Caller.Owner => ComponentHarness.Owner,
            Caller.Guest => ComponentHarness.Guest,
            Caller.SignedOut => ComponentHarness.SignedOut,
            _ => null,
        };
        if (state is not null)
        {
            _ = parameters.AddCascadingValue(state);
        }
    }

    /// <summary>One generated event.</summary>
    /// <param name="Element">Which handling element.</param>
    /// <param name="Value">Which option, number or check state.</param>
    /// <param name="Text">Text typed into a text field.</param>
    [DebuggerDisplay("{Element} {Value}")]
    private sealed record Step(int Element, int Value, string Text);

    /// <summary>State the app starts in.</summary>
    /// <param name="Filled">Whether to fill the app before the page opens.</param>
    /// <param name="Pick">Chooses the sandbox runtime and network.</param>
    /// <param name="Container">Whether the agent runs in a container.</param>
    /// <param name="Sharing">Whether sharing is on.</param>
    [DebuggerDisplay("Filled={Filled} Sharing={Sharing}")]
    private sealed record Seed(bool Filled, int Pick, bool Container, bool Sharing);
}
