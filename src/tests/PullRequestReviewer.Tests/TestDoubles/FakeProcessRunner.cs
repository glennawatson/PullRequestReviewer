// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Deterministic in-memory <see cref="IProcessRunner"/> recording executed commands and streaming scripted output lines.</summary>
[DebuggerDisplay("FakeProcessRunner: Invocations={Invocations.Count}")]
internal sealed class FakeProcessRunner : IProcessRunner
{
    /// <summary>Custom handler invoked for each <see cref="RunAsync"/> call.</summary>
    private readonly Func<ProcessSpec, IObserver<string>?, CancellationToken, Task<ProcessResult>> _runHandler;

    /// <summary>Output lines emitted immediately when <see cref="StartAsync"/> launches a long-lived process.</summary>
    private readonly IReadOnlyList<string> _daemonLines;

    /// <summary>Recorded process invocations.</summary>
    private readonly ConcurrentQueue<ProcessSpec> _invocations = new();

    /// <summary>Initializes a new instance of the <see cref="FakeProcessRunner"/> class with a default zero-exit handler.</summary>
    public FakeProcessRunner()
        : this(static (_, _) => new ProcessResult(0, string.Empty, string.Empty), [])
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FakeProcessRunner"/> class.</summary>
    /// <param name="runHandler">Callback producing a <see cref="ProcessResult"/> per command.</param>
    /// <param name="daemonLines">Lines emitted by <see cref="StartAsync"/>.</param>
    public FakeProcessRunner(
        Func<ProcessSpec, IObserver<string>?, ProcessResult> runHandler,
        IReadOnlyList<string> daemonLines)
        : this(WrapSync(runHandler), daemonLines)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FakeProcessRunner"/> class with an asynchronous handler, so a test can hold a process open.</summary>
    /// <param name="runHandler">Callback producing a <see cref="ProcessResult"/> per command.</param>
    /// <param name="daemonLines">Lines emitted by <see cref="StartAsync"/>.</param>
    public FakeProcessRunner(
        Func<ProcessSpec, IObserver<string>?, CancellationToken, Task<ProcessResult>> runHandler,
        IReadOnlyList<string> daemonLines)
    {
        ArgumentNullException.ThrowIfNull(runHandler);
        ArgumentNullException.ThrowIfNull(daemonLines);
        _runHandler = runHandler;
        _daemonLines = daemonLines;
    }

    /// <summary>Gets all recorded process invocations in order.</summary>
    public IReadOnlyList<ProcessSpec> Invocations => [.. _invocations];

    /// <inheritdoc />
    public Task<ProcessResult> RunAsync(
        ProcessSpec spec,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        cancellationToken.ThrowIfCancellationRequested();
        _invocations.Enqueue(spec);
        return _runHandler(spec, outputObserver, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IRunningProcess> StartAsync(
        ProcessSpec spec,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        cancellationToken.ThrowIfCancellationRequested();
        _invocations.Enqueue(spec);

        var running = new FakeRunningProcess();
        foreach (var line in _daemonLines)
        {
            outputObserver?.OnNext(line);
        }

        return Task.FromResult<IRunningProcess>(running);
    }

    /// <summary>Adapts a synchronous handler.</summary>
    /// <param name="runHandler">Synchronous handler.</param>
    /// <returns>Asynchronous handler.</returns>
    private static Func<ProcessSpec, IObserver<string>?, CancellationToken, Task<ProcessResult>> WrapSync(
        Func<ProcessSpec, IObserver<string>?, ProcessResult> runHandler)
    {
        ArgumentNullException.ThrowIfNull(runHandler);
        return (spec, observer, _) => Task.FromResult(runHandler(spec, observer));
    }

    /// <summary>In-memory long-lived process handle.</summary>
    [DebuggerDisplay("FakeRunningProcess: Exited={HasExited}")]
    private sealed class FakeRunningProcess : IRunningProcess
    {
        /// <summary>Atomic exit flag.</summary>
        private int _exited;

        /// <inheritdoc />
        public bool HasExited => Volatile.Read(ref _exited) != 0;

        /// <inheritdoc />
        public ValueTask StopAsync(CancellationToken cancellationToken)
        {
            _ = Interlocked.Exchange(ref _exited, 1);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask DisposeAsync() => StopAsync(CancellationToken.None);
    }
}
