// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the dedicated guest interface over Microsoft Dev Tunnels with anonymous or GitHub/Microsoft OAuth gateway modes.</summary>
[DebuggerDisplay("MicrosoftDevTunnelProvider: Access={_options.DevTunnelAccess}")]
public sealed class MicrosoftDevTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for <c>devtunnel.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"Microsoft\WinGet\Links\devtunnel.exe",
        @"Programs\DevTunnels\devtunnel.exe",
        @"DevTunnels\devtunnel.exe",
        @"scoop\shims\devtunnel.exe",
    ];

    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Initializes a new instance of the <see cref="MicrosoftDevTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    public MicrosoftDevTunnelProvider(TunnelOptions options, ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.DevTunnel;

    /// <inheritdoc/>
    public string DisplayName => _options.DevTunnelAccess switch
    {
        DevTunnelAccessMode.OrganisationOAuth => "Microsoft Dev Tunnels (GitHub/Entra Org OAuth + App Auth)",
        DevTunnelAccessMode.PrivateOwnerOAuth => "Microsoft Dev Tunnels (Private Owner OAuth)",
        DevTunnelAccessMode.AnonymousWithAppAuth => "Microsoft Dev Tunnels (Cross-platform HTTPS + App Invites/OAuth)",
        _ => "Microsoft Dev Tunnels",
    };

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <summary>Builds the <c>devtunnel host</c> command line for <paramref name="localOrigin"/> including OAuth access flags.</summary>
    /// <param name="binaryPath">Resolved path to <c>devtunnel</c>.</param>
    /// <param name="localOrigin">Local Kestrel guest loopback URL.</param>
    /// <param name="options">Tunnel configuration.</param>
    /// <returns>The constructed <see cref="CommandRequest"/>.</returns>
    public static CommandRequest BuildCommand(string binaryPath, Uri localOrigin, TunnelOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        ArgumentNullException.ThrowIfNull(localOrigin);
        ArgumentNullException.ThrowIfNull(options);

        var portText = localOrigin.Port.ToString(CultureInfo.InvariantCulture);
        var args = new List<string> { "host" };
        if (!string.IsNullOrWhiteSpace(options.NamedTunnel))
        {
            args.Add(options.NamedTunnel.Trim());
        }

        args.Add("-p");
        args.Add(portText);

        switch (options.DevTunnelAccess)
        {
            case DevTunnelAccessMode.AnonymousWithAppAuth:
                {
                    args.Add("--allow-anonymous");
                    break;
                }

            case DevTunnelAccessMode.OrganisationOAuth:
                {
                    if (!string.IsNullOrWhiteSpace(options.DevTunnelOrganisation))
                    {
                        args.Add("--org");
                        args.Add(options.DevTunnelOrganisation.Trim());
                    }

                    break;
                }

            case DevTunnelAccessMode.PrivateOwnerOAuth:
                {
                    break;
                }
        }

        return new(binaryPath, args);
    }

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.DevTunnelExecutable, WindowsSubpaths);
        var hint = OperatingSystem.IsWindows()
            ? "Install with: winget install Microsoft.devtunnel (then run: devtunnel user login -g for GitHub OAuth)"
            : "Install devtunnel CLI and authenticate with GitHub OAuth via: devtunnel user login -g";
        return new(Kind, DisplayName, resolved is not null, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.DevTunnelExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("Microsoft devtunnel CLI was not found on this machine.");

        ProcessTunnelSession? session = null;
        var process = await _commandRunner
            .StartLongRunningAsync(
                BuildCommand(binary, localOrigin, _options),
                line => Volatile.Read(ref session)?.ObserveOutputLine(line),
                cancellationToken)
            .ConfigureAwait(false);

        session = new(process, _options.ConfiguredPublicUrl, afterStop: null);
        return session;
    }
}
