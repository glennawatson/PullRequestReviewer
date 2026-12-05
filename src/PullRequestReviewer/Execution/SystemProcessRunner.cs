// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;

namespace PullRequestReviewer.Execution;

/// <summary>Default cross-platform <see cref="IProcessRunner"/> backed by <see cref="Process"/>.</summary>
[DebuggerDisplay("SystemProcessRunner")]
public sealed class SystemProcessRunner : IProcessRunner
{
    /// <summary>Exit code returned when a child process is terminated by a signal.</summary>
    private const int SignalExitCode = 1;

    /// <inheritdoc />
    public async Task<ProcessResult> RunAsync(
        ProcessSpec spec,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);

        using var process = StartConfiguredProcess(spec);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        var outPump = PumpLinesAsync(process.StandardOutput, stdout, outputObserver, cancellationToken);
        var errPump = PumpLinesAsync(process.StandardError, stderr, outputObserver, cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                KillSafe(process);
            }
        }

        await Task.WhenAll(outPump, errPump).ConfigureAwait(false);
        var exitCode = await ReadExitCodeAsync(process, cancellationToken).ConfigureAwait(false);
        return new(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <inheritdoc />
    public Task<IRunningProcess> StartAsync(
        ProcessSpec spec,
        IObserver<string> outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(outputObserver);
        cancellationToken.ThrowIfCancellationRequested();

        var process = StartConfiguredProcess(spec);
        var handle = new RunningProcessHandle(process, outputObserver);
        return Task.FromResult<IRunningProcess>(handle);
    }

    /// <summary>Creates and starts a <see cref="Process"/> configured with redirected UTF-8 streams.</summary>
    /// <param name="spec">Process specification.</param>
    /// <returns>Started process instance.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the OS refuses to start the process.</exception>
    private static Process StartConfiguredProcess(ProcessSpec spec)
    {
        var info = new ProcessStartInfo(spec.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(spec.WorkingDirectory))
        {
            info.WorkingDirectory = spec.WorkingDirectory;
        }

        foreach (var arg in spec.Arguments)
        {
            info.ArgumentList.Add(arg);
        }

        if (spec.Environment is not null)
        {
            foreach (var pair in spec.Environment)
            {
                info.Environment[pair.Key] = pair.Value;
            }
        }

        return Process.Start(info)
            ?? throw new InvalidOperationException($"Failed to start process '{spec.FileName}'.");
    }

    /// <summary>Reads lines from <paramref name="reader"/> into <paramref name="buffer"/> and <paramref name="observer"/>.</summary>
    /// <param name="reader">Redirected stream reader.</param>
    /// <param name="buffer">Optional string accumulator.</param>
    /// <param name="observer">Optional live line observer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the stream pump.</returns>
    private static async Task PumpLinesAsync(
        StreamReader reader,
        StringBuilder? buffer,
        IObserver<string>? observer,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            _ = buffer?.AppendLine(line);
            observer?.OnNext(line);
        }
    }

    /// <summary>Reads the process exit code safely across .NET 10 and .NET 11.</summary>
    /// <param name="process">Exited process.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Exit code or <see cref="SignalExitCode"/> when terminated by a signal.</returns>
    private static async ValueTask<int> ReadExitCodeAsync(Process process, CancellationToken cancellationToken)
    {
#if NET11_0_OR_GREATER
        var status = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
        return status is { Signal: null, ExitCode: int code } ? code : SignalExitCode;
#else
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
#endif
    }

    /// <summary>Terminates a process tree while ignoring already-exited races.</summary>
    /// <param name="process">Target process.</param>
    private static void KillSafe(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Process exited concurrently.
        }
    }

    /// <summary>Manages lifetime and background stream pumps for a long-running process.</summary>
    private sealed class RunningProcessHandle : IRunningProcess
    {
        /// <summary>Owned OS process.</summary>
        private readonly Process _process;

        /// <summary>Cancels background output readers on disposal.</summary>
        private readonly CancellationTokenSource _pumpCts = new();

        /// <summary>Background pump tasks.</summary>
        private readonly Task _pumps;

        /// <summary>Atomic disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="RunningProcessHandle"/> class.</summary>
        /// <param name="process">Started process.</param>
        /// <param name="observer">Line observer.</param>
        public RunningProcessHandle(Process process, IObserver<string> observer)
        {
            _process = process;
            var token = _pumpCts.Token;
            var outTask = PumpLinesAsync(process.StandardOutput, buffer: null, observer, token);
            var errTask = PumpLinesAsync(process.StandardError, buffer: null, observer, token);
            _pumps = Task.WhenAll(outTask, errTask);
        }

        /// <inheritdoc />
        public bool HasExited => _process.HasExited;

        /// <inheritdoc />
        public async ValueTask StopAsync(CancellationToken cancellationToken)
        {
            if (!_process.HasExited)
            {
                KillSafe(_process);
                await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }

            await _pumpCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await _pumps.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when stopping stream pumps.
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _pumpCts.Dispose();
                _process.Dispose();
            }
        }
    }
}
