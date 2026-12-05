// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;

namespace PullRequestReviewer.Security;

/// <summary>
/// Security audit trail. Entries are published on <see cref="Entries"/>; the host writes them to its logging
/// providers and Admin Mode shows the most recent ones.
/// </summary>
[DebuggerDisplay("SecurityAuditLog")]
public sealed class SecurityAuditLog : IDisposable
{
    /// <summary>Entries replayed to a newly opened Admin Mode view.</summary>
    private const int RecentCapacity = 500;

    /// <summary>Longest text kept in one field, so a client cannot bloat the log.</summary>
    private const int MaxFieldChars = 300;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Replays recent entries to subscribers.</summary>
    private readonly ReplaySignal<AuditEntry> _recent = new(RecentCapacity, TimeSpan.MaxValue);

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="SecurityAuditLog"/> class.</summary>
    /// <param name="timeProvider">Clock provider.</param>
    public SecurityAuditLog(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Gets a stream of entries that replays the most recent ones first.</summary>
    public IObservable<AuditEntry> Entries => _recent;

    /// <summary>Records an event.</summary>
    /// <param name="category">Area, for example <c>auth</c>.</param>
    /// <param name="action">What happened.</param>
    /// <param name="outcome"><c>success</c>, <c>denied</c>, <c>failure</c> or <c>info</c>.</param>
    /// <param name="actor">Who did it.</param>
    /// <param name="source">Where it came from.</param>
    /// <param name="target">What it affected.</param>
    /// <param name="detail">Short extra context.</param>
    /// <returns>The recorded entry.</returns>
    public AuditEntry Record(
        string category,
        string action,
        string outcome,
        string actor,
        string? source,
        string? target,
        string? detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        var entry = new AuditEntry(
            _timeProvider.GetUtcNow(),
            Clean(category)!,
            Clean(action)!,
            Clean(outcome)!,
            Clean(actor)!,
            Clean(source),
            Clean(target),
            Clean(detail));

        if (Volatile.Read(ref _disposed) == 0)
        {
            _recent.OnNext(entry);
        }

        return entry;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _recent.Dispose();
        }
    }

    /// <summary>Removes control characters (so one entry cannot forge another log line) and caps the length.</summary>
    /// <param name="value">Raw field value.</param>
    /// <returns>Cleaned value, or <see langword="null"/>.</returns>
    private static string? Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var builder = new StringBuilder(Math.Min(value.Length, MaxFieldChars));
        foreach (var ch in value)
        {
            if (builder.Length >= MaxFieldChars)
            {
                _ = builder.Append('…');
                break;
            }

            _ = builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        return builder.ToString();
    }
}
