// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary><see cref="ITunnelProvider"/> for ngrok static domains and optional OAuth edge protection (<c>ngrok</c>).</summary>
[DebuggerDisplay("NgrokTunnelProvider")]
public sealed class NgrokTunnelProvider : ITunnelProvider
{
    /// <summary>Ngrok CLI binary name.</summary>
    private const string BinaryName = "ngrok";

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _runner;

    /// <summary>Initializes a new instance of the <see cref="NgrokTunnelProvider"/> class.</summary>
    /// <param name="runner">Process runner.</param>
    public NgrokTunnelProvider(IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <inheritdoc />
    public TunnelKind Kind => TunnelKind.Ngrok;

    /// <inheritdoc />
    public string DisplayName => "ngrok (Persistent Free URL)";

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
        // The authtoken is passed in NGROK_AUTHTOKEN each time the tunnel starts, so there is no separate sign-in
        // step that would put the token on a command line.
        ArgumentNullException.ThrowIfNull(settings);
        return null;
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
        var staticUri = TunnelSessionHelpers.TryParseConfiguredUri(settings.NgrokDomain);

        return TunnelSessionHelpers.StartCliTunnelAsync(
            TunnelKind.Ngrok,
            _runner,
            new(binary, args, Environment: BuildEnvironment(settings)),
            staticUri,
            cancellationToken);
    }

    /// <summary>Builds <c>ngrok http</c> CLI arguments including static domain and OAuth options.</summary>
    /// <param name="localOrigin">Local web origin.</param>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Argument list; it never contains the authtoken.</returns>
    internal static IReadOnlyList<string> BuildArguments(Uri localOrigin, TunnelSettings settings)
    {
        var portText = localOrigin.Port.ToString(CultureInfo.InvariantCulture);
        var args = new List<string> { "http", portText, "--log", "stdout" };
        CliProcessHelpers.AppendOption(args, "--url", settings.NgrokDomain);
        CliProcessHelpers.AppendOption(args, "--oauth", settings.NgrokOAuthProvider);
        return args;
    }

    /// <summary>Builds the environment carrying the ngrok authtoken, which keeps it out of the process list.</summary>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Environment overrides, or <see langword="null"/> when no token is configured.</returns>
    internal static Dictionary<string, string?>? BuildEnvironment(TunnelSettings settings) =>
        string.IsNullOrWhiteSpace(settings.NgrokAuthToken)
            ? null
            : new(StringComparer.Ordinal) { ["NGROK_AUTHTOKEN"] = settings.NgrokAuthToken.Trim() };
}
