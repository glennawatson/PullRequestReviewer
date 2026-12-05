// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that open, close and sign in to every tunnel provider with any settings and any CLI output.</summary>
[DebuggerDisplay("TunnelFuzzTests")]
public sealed class TunnelFuzzTests
{
    /// <summary>Sequences tried against the tunnel host.</summary>
    private const long Sequences = 300;

    /// <summary>Cases tried against the address reader, which waits briefly when no address appears.</summary>
    private const long AnnouncementCases = 60;

    /// <summary>Real clients started, each a short shell process.</summary>
    private const long ExitingClientCases = 40;

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 8;

    /// <summary>Most generated output lines.</summary>
    private const int MaxLines = 6;

    /// <summary>Weight of an address-like line against any text.</summary>
    private const int AddressWeight = 2;

    /// <summary>A line every provider recognises as its public address, so starting never waits for the full announcement timeout.</summary>
    private const string AnnouncedLine = "INF |  https://demo.trycloudflare.com  |";

    /// <summary>How long the address reader waits for a client that ends straight away; long enough to see it end.</summary>
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(10);

    /// <summary>How long the address reader waits in the direct fuzz test.</summary>
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(30);

    /// <summary>Every tunnel kind.</summary>
    private static readonly TunnelKind[] Kinds = Enum.GetValues<TunnelKind>();

    /// <summary>Exceptions the tunnel host uses to refuse a request.</summary>
    private static readonly Type[] Refusals =
    [
        typeof(InvalidOperationException), typeof(ObjectDisposedException), typeof(ArgumentException), typeof(OperationCanceledException), typeof(UriFormatException),
    ];

    /// <summary>Output lines a tunnel CLI could print, some with addresses in the shapes providers announce.</summary>
    private static readonly Gen<string> OutputLine = Gen.Frequency(
        (AddressWeight, FuzzInputs.Address.Select(static a => $"Connect via browser: {a}")),
        (AddressWeight, FuzzInputs.Address.Select(static a => $"INF |  {a}  |")),
        (1, FuzzInputs.Text));

    /// <summary>Results a CLI command could finish with.</summary>
    private static readonly Gen<ProcessResult> AnyResult =
        Gen.Select(Gen.Int[-1, 3], FuzzInputs.Text, FuzzInputs.Text, static (code, output, error) => new ProcessResult(code, output, error));

    /// <summary>What one step of a sequence does.</summary>
    private enum StepKind
    {
        /// <summary>Start sharing with the saved provider.</summary>
        StartSaved = 0,

        /// <summary>Start sharing with a chosen provider.</summary>
        StartChosen = 1,

        /// <summary>Stop sharing.</summary>
        Stop = 2,

        /// <summary>Run a provider's sign-in command.</summary>
        Authorize = 3,

        /// <summary>List the providers.</summary>
        List = 4,

        /// <summary>Start with a cancelled token.</summary>
        StartCancelled = 5,

        /// <summary>Shut the host down.</summary>
        Dispose = 6,
    }

    /// <summary>Verifies any sequence of starts, stops and sign-ins with any settings leaves the host's status matching what it last reported.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TunnelHost_AnySequence_StatusMatchesLastResult(CancellationToken cancellationToken)
    {
        var steps = Gen.Select(Gen.Enum<StepKind>(), Gen.Int[0, Kinds.Length - 1], static (kind, pick) => new Step(kind, Kinds[pick])).Array[1, MaxSteps];

        // Most hosts have every provider; some lack a few, as a build without one would.
        var providerMask = Gen.Frequency((AddressWeight, Gen.Const(-1)), (1, Gen.Int));
        await Gen.Select(FuzzInputs.Settings, OutputLine.Array[0, MaxLines], AnyResult, steps, providerMask).SampleAsync(
            async (settings, lines, result, sequence, mask) => await RunSequenceAsync(settings, [.. lines, AnnouncedLine], result, sequence, mask, cancellationToken),
            iter: Sequences);
    }

    /// <summary>Verifies the address reader accepts only an absolute address from any output, and gives up cleanly when none appears or it is cancelled.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartCliTunnel_AnyOutput_FindsOnlyAbsoluteAddress(CancellationToken cancellationToken)
    {
        var known = Gen.Frequency((1, FuzzInputs.AnyUri.Select(static u => (Uri?)u)), (AddressWeight, Gen.Const((Uri?)null)));
        await Gen.Select(OutputLine.Array[0, MaxLines], known, Gen.Enum<TunnelKind>(), Gen.Bool).SampleAsync(
            async (lines, knownUri, kind, cancel) =>
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (cancel)
                {
                    await cts.CancelAsync();
                }

                try
                {
                    var runner = new FakeProcessRunner(static (_, _) => new(0, string.Empty, string.Empty), lines);
                    await using var session = await TunnelSessionHelpers.StartCliTunnelAsync(kind, runner, new("tunnel-cli", []), knownUri, ShortWait, cts.Token);
                    if (session.PublicUri is { IsAbsoluteUri: false } relative || session.Kind != kind)
                    {
                        throw new InvalidDataException($"{session.Kind} session for {kind} at {session.PublicUri}");
                    }

                    // Disposing again, as the using block does, must be harmless.
                    await session.DisposeAsync();
                }
                catch (OperationCanceledException) when (cancel)
                {
                    // Cancelling before start is refused, which is the expected outcome.
                }
            },
            iter: AnnouncementCases);
    }

    /// <summary>Verifies manual sharing, started from a host built with only the settings and a runner, always shares an absolute address.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task ManualTunnel_AnyAddress_SharesAnAbsoluteAddress(CancellationToken cancellationToken) =>
        Gen.Select(FuzzInputs.OptionalText, FuzzInputs.Address.Null()).SampleAsync(
            async (typed, address) =>
            {
                var path = Path.Combine(Path.GetTempPath(), $"prr-manual-fuzz-{Guid.NewGuid():N}.json");
                try
                {
                    var settings = ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { Provider = TunnelKind.Manual, PublicBaseUrl = address ?? typed } };
                    using var store = new ReviewerSettingsStore(settings, path);
                    await using var host = new TunnelHost(store, new FakeProcessRunner());
                    var status = await host.StartAsync(TunnelKind.Manual, cancellationToken);
                    var session = await new ManualTunnelProvider().StartAsync(new("http://127.0.0.1:5190/"), settings.Tunnel, cancellationToken);
                    var shared = session.PublicUri;
                    await session.DisposeAsync();
                    await session.DisposeAsync();
                    if (status.PublicUri is not { IsAbsoluteUri: true } || shared is not { IsAbsoluteUri: true } || session.Kind != TunnelKind.Manual)
                    {
                        throw new InvalidDataException($"Manual sharing of {address ?? typed} gave {status.PublicUri} and {shared}");
                    }
                }
                finally
                {
                    File.Delete(path);
                }
            },
            iter: AnnouncementCases);

    /// <summary>
    /// Verifies a real tunnel client that ends straight away is refused unless it printed an address first, and the
    /// start never hangs. The client is a shell that prints generated lines and exits.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartCliTunnel_ClientExitsAtOnce_RefusedUnlessAddressPrinted(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Uses /bin/sh.");
        }

        await OutputLine.Array[0, MaxLines].SampleAsync(
            async lines =>
            {
                var folder = Directory.CreateTempSubdirectory("prr-tunnel-exit-").FullName;
                try
                {
                    var file = Path.Combine(folder, "out.txt");
                    await File.WriteAllLinesAsync(file, lines, cancellationToken);
                    var spec = new ProcessSpec("/bin/sh", ["-c", "cat \"$1\"", "sh", file], folder);

                    // The lines the client really prints, read the way the app reads them, are what an address may come from.
                    var printed = new PrintedLines();
                    _ = await new SystemProcessRunner().RunAsync(spec, printed, cancellationToken);
                    await CheckExitingClientAsync(spec, printed.Snapshot(), cancellationToken);
                }
                finally
                {
                    Directory.Delete(folder, recursive: true);
                }
            },
            iter: ExitingClientCases,
            threads: 1);
    }

    /// <summary>Starts a client that exits at once and checks the start either shares a printed address or is refused.</summary>
    /// <param name="spec">Client process.</param>
    /// <param name="lines">Lines it prints.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when an address appears that the client never printed.</exception>
    private static async Task CheckExitingClientAsync(ProcessSpec spec, List<string> lines, CancellationToken cancellationToken)
    {
        try
        {
            await using var session = await TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.Cloudflare, new SystemProcessRunner(), spec, knownPublicUri: null, ExitWait, cancellationToken);
            if (session.PublicUri is { } shared && !lines.Exists(l => CliProcessHelpers.TryExtractHttpsUri(l) == shared))
            {
                throw new InvalidDataException($"Shared {shared}, which the client never printed");
            }
        }
        catch (InvalidOperationException)
        {
            // The client ended before printing an address, which refuses the start.
        }
    }

    /// <summary>Runs one sequence against a tunnel host built with every provider.</summary>
    /// <param name="settings">Settings to save.</param>
    /// <param name="lines">Lines the tunnel CLIs print.</param>
    /// <param name="result">Result every CLI command finishes with.</param>
    /// <param name="sequence">Steps to run.</param>
    /// <param name="providerMask">Which built-in providers the host gets, one bit each.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunSequenceAsync(ReviewerSettings settings, string[] lines, ProcessResult result, Step[] sequence, int providerMask, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"prr-tunnel-fuzz-{Guid.NewGuid():N}.json");
        try
        {
            using var store = new ReviewerSettingsStore(settings, path);
            var runner = new FakeProcessRunner((_, _) => result, lines);
            TunnelHost host;
            try
            {
                host = new(store, runner, SomeProviders(TunnelHost.CreateBuiltInProviders(runner), providerMask));
            }
            catch (UriFormatException) when (ReviewerSettingsValidator.DescribeProblem(settings) is not null)
            {
                // A listener port no address can carry is only possible in settings the checks refuse.
                return;
            }

            await using (host.ConfigureAwait(false))
            {
                foreach (var step in sequence)
                {
                    await ApplyAsync(host, step, cancellationToken);
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Keeps the providers whose bit is set in <paramref name="mask"/>.</summary>
    /// <param name="providers">Built-in providers.</param>
    /// <param name="mask">One bit per provider, in order.</param>
    /// <returns>The kept providers.</returns>
    private static List<ITunnelProvider> SomeProviders(IEnumerable<ITunnelProvider> providers, int mask)
    {
        var kept = new List<ITunnelProvider>();
        var bit = 0;
        foreach (var provider in providers)
        {
            if (((mask >> bit) & 1) != 0)
            {
                kept.Add(provider);
            }

            bit++;
        }

        return kept;
    }

    /// <summary>Applies one step, accepting a clean refusal, and checks the host reports what the step returned.</summary>
    /// <param name="host">Tunnel host.</param>
    /// <param name="step">Step to apply.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the step has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the host's status differs from the result it returned.</exception>
    private static async Task ApplyAsync(TunnelHost host, Step step, CancellationToken cancellationToken)
    {
        try
        {
            var status = await RunStepAsync(host, step, cancellationToken);
            if (status is not null && !Equals(host.Current, status))
            {
                throw new InvalidDataException($"Host reports {host.Current} after returning {status}");
            }
        }
        catch (Exception ex) when (Array.Exists(Refusals, t => t.IsInstanceOfType(ex)))
        {
            // A refused request is an expected outcome for unknown providers, missing sign-in commands and a closed host.
        }
    }

    /// <summary>Runs one step.</summary>
    /// <param name="host">Tunnel host.</param>
    /// <param name="step">Step to run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The status the step returned, or <see langword="null"/> when it returns none.</returns>
    private static async Task<TunnelStatus?> RunStepAsync(TunnelHost host, Step step, CancellationToken cancellationToken)
    {
        switch (step.Kind)
        {
            case StepKind.StartSaved:
            {
                return await host.StartAsync(kindOverride: null, cancellationToken);
            }

            case StepKind.StartChosen:
            {
                return await host.StartAsync(step.Provider, cancellationToken);
            }

            case StepKind.Stop:
            {
                return await host.StopAsync(cancellationToken);
            }

            case StepKind.Authorize:
            {
                _ = await host.AuthorizeProviderAsync(step.Provider, cancellationToken);
                return null;
            }

            case StepKind.StartCancelled:
            {
                return await host.StartAsync(step.Provider, new(canceled: true));
            }

            case StepKind.Dispose:
            {
                await host.DisposeAsync();
                return null;
            }

            default:
            {
                _ = host.GetProviders();
                return null;
            }
        }
    }

    /// <summary>Collects every line a process prints, from both of its output streams.</summary>
    private sealed class PrintedLines : IObserver<string>
    {
        /// <summary>Guards <see cref="_lines"/>, which both output streams add to.</summary>
        private readonly Lock _gate = new();

        /// <summary>Lines printed so far.</summary>
        private readonly List<string> _lines = [];

        /// <summary>Copies the lines printed so far.</summary>
        /// <returns>The lines.</returns>
        public List<string> Snapshot()
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }

        /// <inheritdoc/>
        public void OnNext(string value)
        {
            lock (_gate)
            {
                _lines.Add(value);
            }
        }

        /// <inheritdoc/>
        public void OnError(Exception error)
        {
        }

        /// <inheritdoc/>
        public void OnCompleted()
        {
        }
    }

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Provider">Provider the step names, when it names one.</param>
    [DebuggerDisplay("{Kind} {Provider}")]
    private sealed record Step(StepKind Kind, TunnelKind Provider);
}
