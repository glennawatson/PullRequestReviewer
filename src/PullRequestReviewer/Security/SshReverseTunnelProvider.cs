// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the local host through OpenSSH reverse port forwarding (<c>ssh -N -R</c>) on Windows and Linux.</summary>
[DebuggerDisplay("SshReverseTunnelProvider: Destination={_options.ReverseSshDestination}")]
public sealed class SshReverseTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for built-in OpenSSH <c>ssh.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"OpenSSH\ssh.exe",
        @"Git\usr\bin\ssh.exe",
    ];

    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Initializes a new instance of the <see cref="SshReverseTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    public SshReverseTunnelProvider(TunnelOptions options, ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.ReverseSsh;

    /// <inheritdoc/>
    public string DisplayName => "Reverse SSH Tunnel (built-in Windows/Linux OpenSSH)";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.SshExecutable, WindowsSubpaths);
        var hasDest = !string.IsNullOrWhiteSpace(_options.ReverseSshDestination);
        const string hint = "Set Tunnel:ReverseSshDestination (e.g. user@vps.example.com) and Tunnel:ConfiguredPublicUrl.";
        return new(Kind, DisplayName, resolved is not null && hasDest, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.SshExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("OpenSSH client (ssh) was not found on this machine.");

        if (string.IsNullOrWhiteSpace(_options.ReverseSshDestination))
        {
            throw new InvalidOperationException("TunnelOptions.ReverseSshDestination must be configured for ReverseSsh.");
        }

        var forwardSpec = string.Create(
            CultureInfo.InvariantCulture,
            $"127.0.0.1:{_options.ReverseSshRemotePort}:127.0.0.1:{localOrigin.Port}");

        string[] args =
        [
            "-o",
            "BatchMode=yes",
            "-o",
            "ExitOnForwardFailure=yes",
            "-o",
            "ServerAliveInterval=30",
            "-N",
            "-R",
            forwardSpec,
            _options.ReverseSshDestination.Trim(),
        ];

        ProcessTunnelSession? session = null;
        var process = await _commandRunner
            .StartLongRunningAsync(
                new(binary, args),
                line => Volatile.Read(ref session)?.ObserveOutputLine(line),
                cancellationToken)
            .ConfigureAwait(false);

        session = new(process, _options.ConfiguredPublicUrl, afterStop: null);
        return session;
    }
}
