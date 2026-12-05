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

    /// <summary>Longest line passed on; longer lines are cut so one huge line cannot exhaust memory.</summary>
    private const int MaxLineChars = 8 * 1024;

    /// <summary>Most characters kept per captured stream; output past this is still streamed but not stored.</summary>
    private const int MaxCapturedChars = 2 * 1024 * 1024;

    /// <summary>Characters read from a stream per call.</summary>
    private const int ReadChunkChars = 4096;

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
            RedirectStandardInput = true,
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

        if (!spec.InheritEnvironment)
        {
            info.Environment.Clear();
        }

        if (spec.Environment is not null)
        {
            foreach (var pair in spec.Environment)
            {
                info.Environment[pair.Key] = pair.Value;
            }
        }

        var process = Process.Start(info)
            ?? throw new InvalidOperationException($"Failed to start process '{spec.FileName}'.");

        // Children never read input from the server's own terminal; an empty, closed stdin makes CLIs that
        // wait for piped input continue straight away.
        process.StandardInput.Close();
        return process;
    }

    /// <summary>Reads lines from <paramref name="reader"/> into <paramref name="buffer"/> and <paramref name="observer"/>, cutting long lines and capping the stored text.</summary>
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
        var chunk = new char[ReadChunkChars];
        var line = new StringBuilder();
        var lineTruncated = false;

        while (!cancellationToken.IsCancellationRequested)
        {
            var read = await reader.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            ProcessChunk(chunk.AsSpan(0, read), line, ref lineTruncated, buffer, observer);
        }

        if (line.Length > 0)
        {
            EmitLine(line, lineTruncated, buffer, observer);
        }
    }

    /// <summary>Splits <paramref name="data"/> into lines, emitting each completed line.</summary>
    /// <param name="data">Characters just read.</param>
    /// <param name="line">Line being built.</param>
    /// <param name="lineTruncated">Whether the current line has been cut.</param>
    /// <param name="buffer">Optional string accumulator.</param>
    /// <param name="observer">Optional live line observer.</param>
    private static void ProcessChunk(
        ReadOnlySpan<char> data,
        StringBuilder line,
        ref bool lineTruncated,
        StringBuilder? buffer,
        IObserver<string>? observer)
    {
        foreach (var ch in data)
        {
            switch (ch)
            {
                case '\n':
                {
                    EmitLine(line, lineTruncated, buffer, observer);
                    _ = line.Clear();
                    lineTruncated = false;
                    break;
                }

                case '\r':
                {
                    break;
                }

                default:
                {
                    if (line.Length < MaxLineChars)
                    {
                        _ = line.Append(ch);
                        break;
                    }

                    lineTruncated = true;
                    break;
                }
            }
        }
    }

    /// <summary>Passes one completed line to <paramref name="observer"/> and stores it in <paramref name="buffer"/> while under the capture cap.</summary>
    /// <param name="line">Line text without its newline.</param>
    /// <param name="truncated">Whether characters past <see cref="MaxLineChars"/> were dropped.</param>
    /// <param name="buffer">Optional string accumulator.</param>
    /// <param name="observer">Optional live line observer.</param>
    private static void EmitLine(StringBuilder line, bool truncated, StringBuilder? buffer, IObserver<string>? observer)
    {
        var text = truncated ? $"{line} [line truncated]" : line.ToString();
        if (buffer is not null && buffer.Length + text.Length < MaxCapturedChars)
        {
            _ = buffer.AppendLine(text);
        }

        observer?.OnNext(text);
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
