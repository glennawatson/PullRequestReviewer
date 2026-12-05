// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>A clock that only moves when a test calls <see cref="Advance"/>.</summary>
/// <param name="start">Starting time.</param>
[DebuggerDisplay("ManualTimeProvider: {_now}")]
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    /// <summary>Current time.</summary>
    private DateTimeOffset _now = start;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Moves the clock forward.</summary>
    /// <param name="by">How far to move.</param>
    internal void Advance(TimeSpan by) => _now += by;
}
