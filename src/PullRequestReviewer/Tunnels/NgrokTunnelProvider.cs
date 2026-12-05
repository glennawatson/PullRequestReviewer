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
        ArgumentNullException.ThrowIfNull(settings);
        return string.IsNullOrWhiteSpace(settings.NgrokAuthToken)
            ? null
            : new ProcessSpec(BinaryName, ["config", "add-authtoken", settings.NgrokAuthToken.Trim()]);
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
            new(binary, args),
            staticUri,
            cancellationToken);
    }

    /// <summary>Builds <c>ngrok http</c> CLI arguments including static domain, OAuth and authtoken options.</summary>
    /// <param name="localOrigin">Local web origin.</param>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Argument list.</returns>
    internal static IReadOnlyList<string> BuildArguments(Uri localOrigin, TunnelSettings settings)
    {
        var portText = localOrigin.Port.ToString(CultureInfo.InvariantCulture);
        var args = new List<string> { "http", portText, "--log", "stdout" };
        CliProcessHelpers.AppendOption(args, "--url", settings.NgrokDomain);
        CliProcessHelpers.AppendOption(args, "--oauth", settings.NgrokOAuthProvider);
        CliProcessHelpers.AppendOption(args, "--authtoken", settings.NgrokAuthToken);
        return args;
    }
}
