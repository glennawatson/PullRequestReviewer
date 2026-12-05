// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary><see cref="ITunnelProvider"/> for cross-platform Microsoft Dev Tunnels (<c>devtunnel</c>) with anonymous or GitHub/Entra OAuth access.</summary>
[DebuggerDisplay("DevTunnelProvider")]
public sealed class DevTunnelProvider : ITunnelProvider
{
    /// <summary>Dev Tunnels CLI binary name.</summary>
    private const string BinaryName = "devtunnel";

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _runner;

    /// <summary>Initializes a new instance of the <see cref="DevTunnelProvider"/> class.</summary>
    /// <param name="runner">Process runner.</param>
    public DevTunnelProvider(IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <inheritdoc />
    public TunnelKind Kind => TunnelKind.DevTunnel;

    /// <inheritdoc />
    public string DisplayName => "Microsoft Dev Tunnels (devtunnel)";

    /// <inheritdoc />
    public bool SupportsPersistentUrl => true;

    /// <inheritdoc />
    public bool RequiresAccount => true;

    /// <inheritdoc />
    public bool IsInstalled(TunnelSettings settings) =>
        CliProcessHelpers.FindExecutable(explicitExecutable: null, BinaryName) is not null;

    /// <inheritdoc />
    public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var args = settings.DevTunnelUseGitHubLogin
            ? new[] { "user", "login", "-g", "-d" }
            : new[] { "user", "login", "-d" };
        return new(BinaryName, args);
    }

    /// <inheritdoc />
    public Task<ITunnelSession> StartAsync(
        Uri localOrigin,
        TunnelSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        ArgumentNullException.ThrowIfNull(settings);

        var binary = CliProcessHelpers.FindExecutable(explicitExecutable: null, BinaryName) ?? BinaryName;
        var args = BuildArguments(localOrigin, settings);
        return TunnelSessionHelpers.StartCliTunnelAsync(
            TunnelKind.DevTunnel,
            _runner,
            new(binary, args),
            knownPublicUri: null,
            cancellationToken);
    }

    /// <summary>Builds <c>devtunnel host</c> arguments for the selected <see cref="DevTunnelAuthMode"/>.</summary>
    /// <param name="localOrigin">Local web origin.</param>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Argument list.</returns>
    internal static IReadOnlyList<string> BuildArguments(Uri localOrigin, TunnelSettings settings)
    {
        var portText = localOrigin.Port.ToString(CultureInfo.InvariantCulture);
        var args = new List<string> { "host", "-p", portText };

        if (settings.DevTunnelAuth == DevTunnelAuthMode.AnonymousWithAppInvite)
        {
            args.Add("--allow-anonymous");
        }
        else if (settings.DevTunnelAuth == DevTunnelAuthMode.OrganizationOAuth)
        {
            CliProcessHelpers.AppendOption(args, "--org", settings.DevTunnelOrganization);
        }

        return args;
    }
}
