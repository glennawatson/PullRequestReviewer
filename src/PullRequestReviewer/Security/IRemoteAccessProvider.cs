// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Security;

/// <summary>Pluggable contract for exposing the local Minimal API server to invited external users.</summary>
public interface IRemoteAccessProvider
{
    /// <summary>Gets the provider kind implemented by this instance.</summary>
    TunnelProviderKind Kind { get; }

    /// <summary>Gets the human-readable display name shown in the UI.</summary>
    string DisplayName { get; }

    /// <summary>Gets a value indicating whether this transport streams Server-Sent Events without proxy buffering.</summary>
    bool SupportsServerSentEvents { get; }

    /// <summary>Checks whether this provider's binary or endpoint configuration is ready on the current host.</summary>
    /// <returns>The availability descriptor.</returns>
    TunnelProviderAvailability CheckAvailability();

    /// <summary>Opens an outbound tunnel forwarding external traffic to <paramref name="localOrigin"/>.</summary>
    /// <param name="localOrigin">The local Kestrel loopback origin.</param>
    /// <param name="cancellationToken">Cancels tunnel startup.</param>
    /// <returns>The running remote access session.</returns>
    Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken);
}
