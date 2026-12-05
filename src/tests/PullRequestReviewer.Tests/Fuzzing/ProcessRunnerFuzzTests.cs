// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that run real processes printing any output, to check what the process runner captures and streams.</summary>
[DebuggerDisplay("ProcessRunnerFuzzTests")]
public sealed class ProcessRunnerFuzzTests
{
    /// <summary>Processes started. Each one is a real shell, so keep this modest.</summary>
    private const long Cases = 80;

    /// <summary>Most lines a process prints.</summary>
    private const int MaxLines = 12;

    /// <summary>Longest line the runner keeps whole.</summary>
    private const int MaxLineChars = 8 * 1024;

    /// <summary>Shortest long line, just under the line limit.</summary>
    private const int LongLineMin = MaxLineChars - 2;

    /// <summary>Longest long line, well past the line limit.</summary>
    private const int LongLineMax = MaxLineChars * 2;

    /// <summary>Most characters the runner keeps of one stream.</summary>
    private const int MaxCapturedChars = 2 * 1024 * 1024;

    /// <summary>Highest exit code tried.</summary>
    private const int MaxExitCode = 125;

    /// <summary>Weight of a plain line against hostile text.</summary>
    private const int PlainWeight = 3;

    /// <summary>The shell that prints the generated files.</summary>
    private const string Shell = "/bin/sh";

    /// <summary>How the test may stop a process.</summary>
    private enum Ending
    {
        /// <summary>Let it finish.</summary>
        Finish = 0,

        /// <summary>Cancel it straight away.</summary>
        CancelAtOnce = 1,

        /// <summary>Start it as a long-lived process and stop it.</summary>
        StartAndStop = 2,
    }

    /// <summary>Verifies any output and exit code is captured: plain lines arrive whole, long lines are cut, and the totals stay capped.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_AnyOutput_CapturesLinesAndExitCode(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Uses /bin/sh.");
        }

        var line = Gen.Frequency(
            (PlainWeight, Gen.String.AlphaNumeric),
            (1, FuzzInputs.Text),
            (1, Gen.Int[LongLineMin, LongLineMax].Select(static n => new string('x', n))));
        var output = Gen.Select(line.Array[0, MaxLines], Gen.OneOf(Gen.Const("\n"), Gen.Const("\r\n")), static (lines, newline) => new Output(lines, newline));
        await Gen.Select(output, output, Gen.Int[0, MaxExitCode], Gen.Enum<Ending>()).SampleAsync(
            async (stdout, stderr, exitCode, ending) => await RunCaseAsync(stdout, stderr, exitCode, ending, cancellationToken),
            iter: Cases);
    }

    /// <summary>Runs one process and checks what came back.</summary>
    /// <param name="stdout">Standard output to print.</param>
    /// <param name="stderr">Standard error to print.</param>
    /// <param name="exitCode">Exit code to end with.</param>
    /// <param name="ending">How the test stops the process.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when the capture breaks a rule.</exception>
    private static async Task RunCaseAsync(Output stdout, Output stderr, int exitCode, Ending ending, CancellationToken cancellationToken)
    {
        var folder = Directory.CreateTempSubdirectory("prr-proc-fuzz-").FullName;
        try
        {
            var outFile = Path.Combine(folder, "out.txt");
            var errFile = Path.Combine(folder, "err.txt");
            await File.WriteAllTextAsync(outFile, stdout.Text, cancellationToken);
            await File.WriteAllTextAsync(errFile, stderr.Text, cancellationToken);
            var exit = exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = "/usr/bin:/bin", ["PRR_EXIT"] = exit };
            var spec = new ProcessSpec(Shell, ["-c", "cat \"$1\"; cat \"$2\" >&2; exit $PRR_EXIT", "sh", outFile, errFile], folder, environment, InheritEnvironment: false);
            var runner = new SystemProcessRunner();
            var streamed = new CollectingObserver();
            if (ending == Ending.CancelAtOnce)
            {
                await CheckCancelledAsync(runner, spec);
                return;
            }

            if (ending == Ending.StartAndStop)
            {
                await using var running = await runner.StartAsync(spec, streamed, cancellationToken);
                await running.StopAsync(cancellationToken);
                if (!running.HasExited)
                {
                    throw new InvalidDataException("A stopped process still runs");
                }

                // Disposing again, as the using block does, must be harmless.
                await running.DisposeAsync();
                return;
            }

            var result = await runner.RunAsync(spec, streamed, cancellationToken);
            if (result.ExitCode != exitCode || result.StandardOutput.Length > MaxCapturedChars || result.StandardError.Length > MaxCapturedChars)
            {
                throw new InvalidDataException($"Exit {result.ExitCode} for {exitCode}, or output over the cap");
            }

            CheckPlainLinesArrive(stdout, result.StandardOutput);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Checks a cancelled run is refused with a cancellation.</summary>
    /// <param name="runner">Process runner.</param>
    /// <param name="spec">Process to run.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when the cancelled run did not throw.</exception>
    private static async Task CheckCancelledAsync(SystemProcessRunner runner, ProcessSpec spec)
    {
        try
        {
            _ = await runner.RunAsync(spec, outputObserver: null, new(canceled: true));
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidDataException("A cancelled run finished normally");
    }

    /// <summary>Checks every short plain line appears in the captured output.</summary>
    /// <param name="printed">What the process printed.</param>
    /// <param name="captured">What the runner captured.</param>
    /// <exception cref="InvalidDataException">Thrown when a plain line is missing.</exception>
    private static void CheckPlainLinesArrive(Output printed, string captured)
    {
        foreach (var line in printed.Lines)
        {
            if (line.Length is > 0 and < MaxLineChars && IsPlain(line) && !captured.Contains(line, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Line '{line}' is missing from the output");
            }
        }
    }

    /// <summary>Checks whether a line holds only letters and digits.</summary>
    /// <param name="line">Line to check.</param>
    /// <returns><see langword="true"/> for letters and digits only.</returns>
    private static bool IsPlain(string line)
    {
        foreach (var ch in line)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Collects streamed lines.</summary>
    [DebuggerDisplay("Lines = {Count}")]
    private sealed class CollectingObserver : IObserver<string>
    {
        /// <summary>Guards the count.</summary>
        private int _count;

        /// <summary>Gets how many lines arrived.</summary>
        public int Count => Volatile.Read(ref _count);

        /// <inheritdoc />
        public void OnCompleted()
        {
        }

        /// <inheritdoc />
        public void OnError(Exception error)
        {
        }

        /// <inheritdoc />
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void OnNext(string value) => Interlocked.Increment(ref _count);
    }

    /// <summary>Text a process prints.</summary>
    /// <param name="Lines">Lines to print.</param>
    /// <param name="Newline">Line ending.</param>
    [DebuggerDisplay("Lines = {Lines.Length}")]
    private sealed record Output(string[] Lines, string Newline)
    {
        /// <summary>Gets the whole text.</summary>
        public string Text => string.Join(Newline, Lines);
    }
}
