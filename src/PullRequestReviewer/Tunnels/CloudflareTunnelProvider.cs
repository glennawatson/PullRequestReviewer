// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Tunnels;

/// <summary><see cref="ITunnelProvider"/> for Cloudflare Quick Tunnels (zero account) and Named Tunnels (<c>cloudflared</c>).</summary>
[DebuggerDisplay("CloudflareTunnelProvider")]
public sealed class CloudflareTunnelProvider : ITunnelProvider
{
    /// <summary>Cloudflare CLI binary name.</summary>
    private const string BinaryName = "cloudflared";

    /// <summary>Cloudflare tunnel subcommand.</summary>
    private const string TunnelSubcommand = "tunnel";

    /// <summary>Process runner.</summary>
    private readonly IProcessRunner _runner;

    /// <summary>Initializes a new instance of the <see cref="CloudflareTunnelProvider"/> class.</summary>
    /// <param name="runner">Process runner.</param>
    public CloudflareTunnelProvider(IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <inheritdoc />
    public TunnelKind Kind => TunnelKind.Cloudflare;

    /// <inheritdoc />
    public string DisplayName => "Cloudflare Tunnel (cloudflared)";

    /// <inheritdoc />
    public bool SupportsPersistentUrl => false;

    /// <inheritdoc />
    public bool RequiresAccount => false;

    /// <inheritdoc />
    public bool IsInstalled(TunnelSettings settings) =>
        CliProcessHelpers.FindExecutable(explicitExecutable: null, BinaryName) is not null;

    /// <inheritdoc />
    public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings) =>
        new(BinaryName, [TunnelSubcommand, "login"]);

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
        var configuredUri = !string.IsNullOrWhiteSpace(settings.CloudflareTunnelToken)
            ? TunnelSessionHelpers.TryParseConfiguredUri(settings.PublicBaseUrl)
            : null;

        return TunnelSessionHelpers.StartCliTunnelAsync(
            TunnelKind.Cloudflare,
            _runner,
            new(binary, args, Environment: BuildEnvironment(settings)),
            configuredUri,
            cancellationToken);
    }

    /// <summary>Builds Quick Tunnel or Named Tunnel arguments for <c>cloudflared</c>.</summary>
    /// <param name="localOrigin">Local web origin.</param>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Argument list; it never contains the tunnel token.</returns>
    internal static IReadOnlyList<string> BuildArguments(Uri localOrigin, TunnelSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.CloudflareTunnelToken))
        {
            // The token is passed in TUNNEL_TOKEN so it does not show in the process list.
            return [TunnelSubcommand, "--no-autoupdate", "run"];
        }

        var args = new List<string> { TunnelSubcommand, "--no-autoupdate", "--url", localOrigin.ToString().TrimEnd('/') };
        foreach (var email in settings.CloudflareAllowedEmails)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                continue;
            }

            args.Add("--allowed-mail");
            args.Add(CliProcessHelpers.RequireOptionValue(email, "--allowed-mail"));
        }

        return args;
    }

    /// <summary>Builds the environment carrying a Named Tunnel token.</summary>
    /// <param name="settings">Tunnel settings.</param>
    /// <returns>Environment overrides, or <see langword="null"/> for a Quick Tunnel.</returns>
    internal static Dictionary<string, string?>? BuildEnvironment(TunnelSettings settings) =>
        string.IsNullOrWhiteSpace(settings.CloudflareTunnelToken)
            ? null
            : new(StringComparer.Ordinal) { ["TUNNEL_TOKEN"] = settings.CloudflareTunnelToken.Trim() };
}
