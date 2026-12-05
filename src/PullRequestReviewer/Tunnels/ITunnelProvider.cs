// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary>Provider-agnostic abstraction for starting, stopping and authorizing a tunnel client.</summary>
public interface ITunnelProvider
{
    /// <summary>Gets the tunnel kind handled by this provider.</summary>
    TunnelKind Kind { get; }

    /// <summary>Gets the human-readable provider name.</summary>
    string DisplayName { get; }

    /// <summary>Gets a value indicating whether the provider offers a persistent public hostname across restarts.</summary>
    bool SupportsPersistentUrl { get; }

    /// <summary>Gets a value indicating whether the hosting user needs an account with the provider.</summary>
    bool RequiresAccount { get; }

    /// <summary>Checks whether the tunnel client binary is installed on this machine.</summary>
    /// <param name="settings">Current tunnel settings.</param>
    /// <returns><see langword="true"/> when available; otherwise <see langword="false"/>.</returns>
    bool IsInstalled(TunnelSettings settings);

    /// <summary>Builds an optional CLI command that configures tokens or interactive login for this provider.</summary>
    /// <param name="settings">Current tunnel settings.</param>
    /// <returns>Authorization <see cref="ProcessSpec"/>, or <see langword="null"/> when none is required.</returns>
    ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings);

    /// <summary>Starts forwarding traffic to <paramref name="localOrigin"/> and resolves the public HTTPS endpoint.</summary>
    /// <param name="localOrigin">Localhost HTTP URI of the web app.</param>
    /// <param name="settings">Current tunnel settings.</param>
    /// <param name="cancellationToken">Cancels tunnel startup.</param>
    /// <returns>Active <see cref="ITunnelSession"/>.</returns>
    Task<ITunnelSession> StartAsync(
        Uri localOrigin,
        TunnelSettings settings,
        CancellationToken cancellationToken);
}
