// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the local host over Tailscale Serve (tailnet-only) or Tailscale Funnel (public HTTPS) on Windows and Linux.</summary>
[DebuggerDisplay("TailscaleTunnelProvider: {Kind}")]
public sealed class TailscaleTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for <c>tailscale.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"Tailscale\tailscale.exe",
        @"Tailscale IPN\tailscale.exe",
    ];

    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Whether public Funnel mode is active instead of private Serve mode.</summary>
    private readonly bool _publicFunnel;

    /// <summary>Initializes a new instance of the <see cref="TailscaleTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    /// <param name="publicFunnel"><see langword="true"/> for Tailscale Funnel; <see langword="false"/> for private Tailscale Serve.</param>
    public TailscaleTunnelProvider(TunnelOptions options, ICommandRunner commandRunner, bool publicFunnel)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
        _publicFunnel = publicFunnel;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => _publicFunnel ? TunnelProviderKind.TailscaleFunnel : TunnelProviderKind.TailscaleServe;

    /// <inheritdoc/>
    public string DisplayName => _publicFunnel
        ? "Tailscale Funnel (public ts.net HTTPS)"
        : "Tailscale Serve (private tailnet HTTPS)";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.TailscaleExecutable, WindowsSubpaths);
        var hint = OperatingSystem.IsWindows()
            ? "Install with: winget install Tailscale.Tailscale"
            : "Install tailscale from https://tailscale.com/download/linux.";
        return new(Kind, DisplayName, resolved is not null, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.TailscaleExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("tailscale CLI was not found on this machine.");

        var modeVerb = _publicFunnel ? "funnel" : "serve";
        var targetUrl = localOrigin.ToString().TrimEnd('/');
        ProcessTunnelSession? session = null;

        var process = await _commandRunner
            .StartLongRunningAsync(
                new(binary, [modeVerb, "--yes", targetUrl]),
                line => Volatile.Read(ref session)?.ObserveOutputLine(line),
                cancellationToken)
            .ConfigureAwait(false);

        session = new(
            process,
            _options.ConfiguredPublicUrl,
            async stopToken =>
            {
                _ = await _commandRunner
                    .RunAsync(new(binary, [modeVerb, "reset"]), null, stopToken)
                    .ConfigureAwait(false);
            });
        return session;
    }
}
