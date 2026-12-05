// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace PullRequestReviewer.Execution;

/// <summary>Runs child processes cross-platform using <see cref="ProcessStartInfo.ArgumentList"/> with no shell evaluation.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    /// <inheritdoc/>
    public async Task<CommandResult> RunAsync(
        CommandRequest request,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        cancellationToken.ThrowIfCancellationRequested();

        using var process = CreateProcess(request, request.StandardInput is not null);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var gate = new Lock();

        AttachStreamReaders(process, stdout, stderr, gate, onOutputLine);
        StartOrThrow(process, request.FileName);

        await using var registration = cancellationToken.UnsafeRegister(static state => TryKillProcessTree((Process)state!), process);
        if (request.StandardInput is not null)
        {
            await process.StandardInput.WriteAsync(request.StandardInput.AsMemory(), cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
        }

        var exitCode = await WaitAndReadExitCodeAsync(process, cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            return new(exitCode, stdout.ToString(), stderr.ToString());
        }
    }

    /// <inheritdoc/>
    public Task<IRunningProcess> StartLongRunningAsync(
        CommandRequest request,
        Action<string> onOutputLine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onOutputLine);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        cancellationToken.ThrowIfCancellationRequested();

        var process = CreateProcess(request, redirectInput: false);
        process.EnableRaisingEvents = true;
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null)
            {
                onOutputLine(eventArgs.Data);
            }
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null)
            {
                onOutputLine(eventArgs.Data);
            }
        };

        try
        {
            StartOrThrow(process, request.FileName);
            return Task.FromResult<IRunningProcess>(new ManagedRunningProcess(process));
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    /// <summary>Starts <paramref name="process"/> and begins asynchronous output reading.</summary>
    /// <param name="process">Input process value.</param>
    /// <param name="fileName">Input file name value.</param>
    /// <exception cref="InvalidOperationException">Thrown when the OS fails to start a new process.</exception>
    private static void StartOrThrow(Process process, string fileName)
    {
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>Attaches thread-safe output and error line handlers to <paramref name="process"/>.</summary>
    /// <param name="process">Input process value.</param>
    /// <param name="stdout">Input stdout value.</param>
    /// <param name="stderr">Input stderr value.</param>
    /// <param name="gate">Input gate value.</param>
    /// <param name="onOutputLine">Input on output line value.</param>
    private static void AttachStreamReaders(
        Process process,
        StringBuilder stdout,
        StringBuilder stderr,
        Lock gate,
        Action<string>? onOutputLine)
    {
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null)
            {
                return;
            }

            lock (gate)
            {
                _ = stdout.AppendLine(eventArgs.Data);
            }

            onOutputLine?.Invoke(eventArgs.Data);
        };

        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null)
            {
                return;
            }

            lock (gate)
            {
                _ = stderr.AppendLine(eventArgs.Data);
            }

            onOutputLine?.Invoke(eventArgs.Data);
        };
    }

    /// <summary>Creates a configured <see cref="Process"/> instance without shell execution.</summary>
    /// <param name="request">Input request value.</param>
    /// <param name="redirectInput"><see langword="true"/> to enable redirect input; otherwise, <see langword="false"/>.</param>
    /// <returns>Computed result value.</returns>
    private static Process CreateProcess(CommandRequest request, bool redirectInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        foreach (var arg in request.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        ApplyEnvironmentOverrides(startInfo, request.EnvironmentOverrides);
        return new() { StartInfo = startInfo };
    }

    /// <summary>Applies caller-supplied environment overrides onto <paramref name="startInfo"/>.</summary>
    /// <param name="startInfo">Input start info value.</param>
    /// <param name="overrides">Input overrides value.</param>
    private static void ApplyEnvironmentOverrides(
        ProcessStartInfo startInfo,
        IReadOnlyDictionary<string, string?>? overrides)
    {
        if (overrides is null)
        {
            return;
        }

        foreach (var pair in overrides)
        {
            if (pair.Value is null)
            {
                _ = startInfo.Environment.Remove(pair.Key);
            }
            else
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>Waits for <paramref name="process"/> to exit and reads its exit code cleanly across frameworks.</summary>
    /// <param name="process">Input process value.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task resolving to the operation outcome.</returns>
    private static async Task<int> WaitAndReadExitCodeAsync(Process process, CancellationToken cancellationToken)
    {
#if NET11_0_OR_GREATER
        var status = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
        return status.ExitCode;
#else
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return ReadExitCodeOnly(process);
#endif
    }

#if !NET11_0_OR_GREATER
    /// <summary>Reads the process exit code once exited.</summary>
    /// <param name="process">Input process value.</param>
    /// <returns>Computed result value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadExitCodeOnly(Process process) => process.ExitCode;
#endif

    /// <summary>Terminates a process tree best-effort when running.</summary>
    /// <param name="process">Input process value.</param>
    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process exited concurrently before Kill ran.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Process handle was already closing.
        }
    }

    /// <summary>Tracks a long-running background process handle.</summary>
    private sealed class ManagedRunningProcess : IRunningProcess
    {
        /// <summary>Grace period in seconds when disposing a killed child process.</summary>
        private const int DisposeWaitSeconds = 5;

        /// <summary>The underlying OS process.</summary>
        private readonly Process _process;

        /// <summary>Completion task resolving to the exit code.</summary>
        private readonly Task<int> _completion;

        /// <summary>Atomic disposal guard.</summary>
        private int _disposed;

        /// <summary>Initializes a new instance of the <see cref="ManagedRunningProcess"/> class.</summary>
        /// <param name="process">Input process value.</param>
        public ManagedRunningProcess(Process process)
        {
            _process = process;
            ProcessId = process.Id;
            _completion = WaitAndReadExitCodeAsync(process, CancellationToken.None);
        }

        /// <inheritdoc/>
        public int ProcessId { get; }

        /// <inheritdoc/>
        public Task<int> Completion => _completion;

        /// <inheritdoc/>
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            TryKillProcessTree(_process);
            _ = await _completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            TryKillProcessTree(_process);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(DisposeWaitSeconds));
            try
            {
                _ = await _completion.WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Best-effort wait after kill signal.
            }
            finally
            {
                _process.Dispose();
            }
        }
    }
}
