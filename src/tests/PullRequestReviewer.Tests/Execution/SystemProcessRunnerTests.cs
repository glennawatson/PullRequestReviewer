// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tests.Execution;

/// <summary>Tests for <see cref="SystemProcessRunner"/> using real <c>/bin/sh</c> child processes.</summary>
[DebuggerDisplay("SystemProcessRunnerTests")]
public sealed class SystemProcessRunnerTests
{
    /// <summary>Longest line passed on.</summary>
    private const int MaxLineChars = 8 * 1024;

    /// <summary>Exit code the test script returns.</summary>
    private const int ScriptExitCode = 3;

    /// <summary>Most characters kept per captured stream.</summary>
    private const int MaxCapturedChars = 2 * 1024 * 1024;

    /// <summary>Shell used to run the test scripts.</summary>
    private const string Shell = "/bin/sh";

    /// <summary>Gets how long a run waits before it is cancelled.</summary>
    private static readonly TimeSpan CancelAfter = TimeSpan.FromMilliseconds(200);

    /// <summary>Gets the longest wait for a condition.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    /// <summary>Gets how often a condition is checked.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>Runner under test.</summary>
    private readonly SystemProcessRunner _runner = new();

    /// <summary>Verifies output, errors, line endings, long lines, a final line without a newline, the folder, the environment and the exit code.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_CapturesStreamsAndExitCode(CancellationToken cancellationToken)
    {
        SkipUnlessUnix();
        var lines = new List<string>();
        var observer = new LineObserver(lines);
        var script = $"printf 'one\\r\\n'; echo two >&2; echo \"$PRR_TEST\"; pwd; head -c {MaxLineChars + 1} /dev/zero | tr '\\0' 'a'; echo; printf last; exit {ScriptExitCode}";
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["PRR_TEST"] = "value", ["PATH"] = "/usr/bin:/bin" };
        var spec = new ProcessSpec(Shell, ["-c", script], "/tmp", environment, InheritEnvironment: false);

        var result = await _runner.RunAsync(spec, observer, cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(ScriptExitCode);
        await Assert.That(result.StandardOutput).Contains($"one{Environment.NewLine}");
        await Assert.That(result.StandardOutput).Contains("value");
        await Assert.That(result.StandardOutput).Contains("/tmp");
        await Assert.That(result.StandardOutput).Contains("[line truncated]");
        await Assert.That(result.StandardError).Contains("two");
        await Assert.That(lines).Contains("last");
    }

    /// <summary>Verifies huge output is still streamed but only the first part is stored.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_HugeOutput_IsCapped(CancellationToken cancellationToken)
    {
        SkipUnlessUnix();
        var spec = new ProcessSpec(Shell, ["-c", "yes 0123456789 | head -n 300000"]);

        var result = await _runner.RunAsync(spec, outputObserver: null, cancellationToken);

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.StandardOutput.Length).IsLessThan(MaxCapturedChars);
    }

    /// <summary>Verifies a process killed by a signal reports a failure exit code.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_KilledBySignal_Fails(CancellationToken cancellationToken)
    {
        SkipUnlessUnix();

        var result = await _runner.RunAsync(new(Shell, ["-c", "kill -9 $$"]), outputObserver: null, cancellationToken);

        await Assert.That(result.Succeeded).IsFalse();
    }

    /// <summary>Verifies cancelling a run stops the process and throws.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_Cancelled_KillsAndThrows()
    {
        SkipUnlessUnix();
        using var cts = new CancellationTokenSource(CancelAfter);

        await Assert.That(async () => await _runner.RunAsync(new(Shell, ["-c", "sleep 30"]), outputObserver: null, cts.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Verifies a long-running process streams output, stops on request, and can be disposed twice.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAsync_StreamsAndStops(CancellationToken cancellationToken)
    {
        SkipUnlessUnix();
        var observer = new LineObserver([]);
        var running = await _runner.StartAsync(new(Shell, ["-c", "echo ready; sleep 30"]), observer, cancellationToken);

        await WaitUntilAsync(() => observer.Contains("ready"), cancellationToken);
        await Assert.That(running.HasExited).IsFalse();

        await running.StopAsync(cancellationToken);
        await Assert.That(running.HasExited).IsTrue();
        await running.DisposeAsync();
        await running.DisposeAsync();
    }

    /// <summary>Verifies stopping a process that already exited is safe.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAsync_AlreadyExited_StopsCleanly(CancellationToken cancellationToken)
    {
        SkipUnlessUnix();
        await using var running = await _runner.StartAsync(new(Shell, ["-c", "true"]), new LineObserver([]), cancellationToken);

        await WaitUntilAsync(() => running.HasExited, cancellationToken);
        await running.StopAsync(cancellationToken);
    }

    /// <summary>Verifies a cancelled start throws before starting anything.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAsync_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.That(async () => await _runner.StartAsync(new(Shell, ["-c", "true"]), new LineObserver([]), cts.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Waits until <paramref name="condition"/> holds, checking every few milliseconds, for at most <see cref="WaitLimit"/>.</summary>
    /// <param name="condition">Condition to wait for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(WaitLimit);
        using var timer = new PeriodicTimer(PollInterval);
        while (!condition())
        {
            _ = await timer.WaitForNextTickAsync(limit.Token);
        }
    }

    /// <summary>Skips the test on Windows, which has no <c>/bin/sh</c>.</summary>
    private static void SkipUnlessUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Uses /bin/sh.");
        }
    }

    /// <summary>Collects lines from a running process.</summary>
    /// <param name="lines">Destination list.</param>
    [DebuggerDisplay("LineObserver")]
    private sealed class LineObserver(List<string> lines) : IObserver<string>
    {
        /// <summary>Guards the destination list across the two stream readers.</summary>
        private readonly Lock _gate = new();

        /// <summary>Checks whether <paramref name="value"/> was received.</summary>
        /// <param name="value">Line.</param>
        /// <returns><see langword="true"/> when received.</returns>
        public bool Contains(string value)
        {
            lock (_gate)
            {
                return lines.Contains(value);
            }
        }

        /// <inheritdoc />
        public void OnCompleted()
        {
        }

        /// <inheritdoc />
        public void OnError(Exception error)
        {
        }

        /// <inheritdoc />
        public void OnNext(string value)
        {
            lock (_gate)
            {
                lines.Add(value);
            }
        }
    }
}
