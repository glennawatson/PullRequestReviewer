// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PullRequestReviewer.Web.Security;

/// <summary>Counts open Blazor circuits per collaborator invite, so one invite cannot hold unbounded server memory.</summary>
[DebuggerDisplay("GuestCircuitLimiter")]
public sealed class GuestCircuitLimiter
{
    /// <summary>Most open pages (circuits) per invite.</summary>
    private const int MaxCircuitsPerInvite = 10;

    /// <summary>Open circuit counts keyed by invite ID.</summary>
    private readonly Dictionary<string, int> _counts = [with(StringComparer.Ordinal)];

    /// <summary>Synchronizes <see cref="_counts"/>.</summary>
    private readonly Lock _lock = new();

    /// <summary>Gets the most open pages one invite may have.</summary>
    public static int Limit => MaxCircuitsPerInvite;

    /// <summary>Claims a circuit slot for <paramref name="inviteId"/>.</summary>
    /// <param name="inviteId">Invite ID.</param>
    /// <returns><see langword="true"/> when under the limit.</returns>
    public bool TryEnter(string inviteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);
        lock (_lock)
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(_counts, inviteId, out _);
            if (count >= MaxCircuitsPerInvite)
            {
                return false;
            }

            count++;
            return true;
        }
    }

    /// <summary>Releases a circuit slot for <paramref name="inviteId"/>.</summary>
    /// <param name="inviteId">Invite ID.</param>
    public void Exit(string inviteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);
        lock (_lock)
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrNullRef(_counts, inviteId);
            if (Unsafe.IsNullRef(ref count))
            {
                return;
            }

            count--;
            if (count <= 0)
            {
                _ = _counts.Remove(inviteId);
            }
        }
    }
}
