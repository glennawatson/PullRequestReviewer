// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Security;

/// <summary>Captures bounded in-memory security audit events with a <see cref="ReactiveUI.Primitives"/> replay stream.</summary>
[DebuggerDisplay("SecurityAuditLog: Capacity={MaxEntries}")]
public sealed class SecurityAuditLog : IDisposable
{
    /// <summary>Maximum audit records retained in memory.</summary>
    private const int MaxEntriesValue = 256;

    /// <summary>Clock provider supplying event timestamps.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Bounded replay signal broadcasting audit events.</summary>
    private readonly ReplaySignal<SecurityAuditEntry> _entries = new(MaxEntriesValue, TimeSpan.MaxValue);

    /// <summary>Synchronizes snapshot list reads and writes.</summary>
    private readonly Lock _gate = new();

    /// <summary>Ring-trimmed recent entries for synchronous API reads.</summary>
    private readonly List<SecurityAuditEntry> _recent = [];

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="SecurityAuditLog"/> class.</summary>
    public SecurityAuditLog()
        : this(TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SecurityAuditLog"/> class.</summary>
    /// <param name="timeProvider">The clock provider.</param>
    public SecurityAuditLog(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Gets the maximum audit records retained in memory.</summary>
    public static int MaxEntries => MaxEntriesValue;

    /// <summary>Gets the observable stream of buffered and live audit entries.</summary>
    public IObservable<SecurityAuditEntry> Entries => _entries;

    /// <summary>Records a security audit event.</summary>
    /// <param name="actor">The actor performing the action.</param>
    /// <param name="category">The audit category.</param>
    /// <param name="summary">The event summary.</param>
    public void Record(string actor, string category, string summary)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);

        var entry = new SecurityAuditEntry(_timeProvider.GetUtcNow(), actor, category, summary);
        lock (_gate)
        {
            if (_recent.Count >= MaxEntriesValue)
            {
                _recent.RemoveAt(0);
            }

            _recent.Add(entry);
        }

        _entries.OnNext(entry);
    }

    /// <summary>Returns recent audit entries ordered newest first.</summary>
    /// <returns>A snapshot of recorded audit entries.</returns>
    public IReadOnlyList<SecurityAuditEntry> SnapshotRecent()
    {
        lock (_gate)
        {
            var copy = new SecurityAuditEntry[_recent.Count];
            for (var i = 0; i < _recent.Count; i++)
            {
                copy[i] = _recent[_recent.Count - 1 - i];
            }

            return copy;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _entries.Dispose();
    }
}
