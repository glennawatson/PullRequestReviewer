// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary><see cref="ITunnelProvider"/> for Tailscale Serve (private tailnet) and Tailscale Funnel (public HTTPS).</summary>
[DebuggerDisplay("TailscaleTunnelProvider: Public={_publicFunnel}")]
public sealed class TailscaleTunnelProvider : ITunnelProvider
{
    /// <summary>Tailscale CLI binary name.</summary>
    private const string BinaryName = "tailscale";

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _runner;

    /// <summary>Whether to expose public Funnel HTTPS rather than tailnet-only Serve.</summary>
    private readonly bool _publicFunnel;

    /// <summary>Initializes a new instance of the <see cref="TailscaleTunnelProvider"/> class.</summary>
    /// <param name="runner">Process runner.</param>
    /// <param name="publicFunnel"><see langword="true"/> for Tailscale Funnel; <see langword="false"/> for Tailscale Serve.</param>
    public TailscaleTunnelProvider(IProcessRunner runner, bool publicFunnel)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
        _publicFunnel = publicFunnel;
    }

    /// <inheritdoc />
    public TunnelKind Kind => _publicFunnel ? TunnelKind.TailscaleFunnel : TunnelKind.TailscaleServe;

    /// <inheritdoc />
    public string DisplayName => _publicFunnel ? "Tailscale Funnel (Public HTTPS)" : "Tailscale Serve (Private Tailnet)";

    /// <inheritdoc />
    public bool SupportsPersistentUrl => true;

    /// <inheritdoc />
    public bool RequiresAccount => true;

    /// <inheritdoc />
    public bool IsInstalled(TunnelSettings settings) =>
        CliProcessHelpers.FindExecutable(explicitExecutable: null, BinaryName) is not null;

    /// <inheritdoc />
    public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings) =>
        new(BinaryName, ["login"]);

    /// <inheritdoc />
    public Task<ITunnelSession> StartAsync(
        Uri localOrigin,
        TunnelSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        ArgumentNullException.ThrowIfNull(settings);

        var binary = CliProcessHelpers.FindExecutable(explicitExecutable: null, BinaryName) ?? BinaryName;
        var mode = _publicFunnel ? "funnel" : "serve";
        var portText = localOrigin.Port.ToString(CultureInfo.InvariantCulture);
        var configuredUri = TunnelSessionHelpers.TryParseConfiguredUri(settings.PublicBaseUrl);

        return TunnelSessionHelpers.StartCliTunnelAsync(
            Kind,
            _runner,
            new(binary, [mode, portText]),
            configuredUri,
            cancellationToken);
    }
}
