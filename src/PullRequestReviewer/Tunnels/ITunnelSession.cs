// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tunnels;

/// <summary>Represents a live tunnel connection forwarding external HTTPS traffic to localhost.</summary>
public interface ITunnelSession : IAsyncDisposable
{
    /// <summary>Gets the provider kind running this session.</summary>
    TunnelKind Kind { get; }

    /// <summary>Gets the discovered or configured public HTTPS URI.</summary>
    Uri? PublicUri { get; }

    /// <summary>Gets an observable stream emitting whether the tunnel remains active.</summary>
    IObservable<bool> IsActive { get; }

    /// <summary>Gets a replayed observable stream of CLI log lines from the tunnel client.</summary>
    IObservable<string> Logs { get; }
}
