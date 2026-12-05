// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Web.Security;

/// <summary>The two loopback ports the server listens on, fixed at start-up.</summary>
/// <param name="OwnerPort">Port for the machine owner; tunnels never forward here.</param>
/// <param name="GuestPort">Port tunnels forward to; collaborators need a session cookie and never get Admin Mode.</param>
[DebuggerDisplay("ListenerPorts: Owner={OwnerPort}, Guest={GuestPort}")]
public sealed record ListenerPorts(int OwnerPort, int GuestPort)
{
    /// <summary>Reads the ports from <paramref name="settings"/>.</summary>
    /// <param name="settings">Settings loaded at start-up.</param>
    /// <returns>Distinct owner and guest ports.</returns>
    public static ListenerPorts FromSettings(ReviewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.EffectiveListenPort, settings.EffectiveGuestListenPort);
    }
}
