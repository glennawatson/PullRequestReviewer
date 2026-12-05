// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the local host over Cloudflare Quick Tunnels or Named Tunnels on Windows and Linux.</summary>
[DebuggerDisplay("CloudflareTunnelProvider: Executable={_options.CloudflaredExecutable}")]
public sealed class CloudflareTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for <c>cloudflared.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"cloudflared\cloudflared.exe",
        @"Cloudflare\cloudflared\cloudflared.exe",
        @"Microsoft\WinGet\Links\cloudflared.exe",
        @"scoop\shims\cloudflared.exe",
    ];

    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Initializes a new instance of the <see cref="CloudflareTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    public CloudflareTunnelProvider(TunnelOptions options, ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.Cloudflared;

    /// <inheritdoc/>
    public string DisplayName => string.IsNullOrWhiteSpace(_options.NamedTunnel)
        ? "Cloudflare Quick Tunnel (zero-account HTTPS)"
        : $"Cloudflare Named Tunnel ({_options.NamedTunnel})";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => !string.IsNullOrWhiteSpace(_options.NamedTunnel);

    /// <summary>Builds the <c>cloudflared tunnel</c> command line for <paramref name="localOrigin"/>.</summary>
    /// <param name="binaryPath">Resolved path to <c>cloudflared</c>.</param>
    /// <param name="localOrigin">Local Kestrel loopback URL.</param>
    /// <param name="options">Tunnel configuration.</param>
    /// <returns>The constructed <see cref="CommandRequest"/>.</returns>
    public static CommandRequest BuildCommand(string binaryPath, Uri localOrigin, TunnelOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        ArgumentNullException.ThrowIfNull(localOrigin);
        ArgumentNullException.ThrowIfNull(options);

        var targetUrl = localOrigin.ToString().TrimEnd('/');
        var args = new List<string> { "tunnel", "--no-autoupdate" };

        if (!string.IsNullOrWhiteSpace(options.NamedTunnel))
        {
            args.Add("run");
            args.Add("--url");
            args.Add(targetUrl);
            args.Add(options.NamedTunnel.Trim());
            return new(binaryPath, args);
        }

        foreach (var email in options.AllowedEmails)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                continue;
            }

            args.Add("--allowed-mail");
            args.Add(email.Trim());
        }

        args.Add("--url");
        args.Add(targetUrl);
        return new(binaryPath, args);
    }

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.CloudflaredExecutable, WindowsSubpaths);
        var hint = OperatingSystem.IsWindows()
            ? "Install with: winget install Cloudflare.cloudflared"
            : "Install cloudflared from your Linux package manager or Cloudflare's repository.";
        return new(Kind, DisplayName, resolved is not null, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.CloudflaredExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("cloudflared executable was not found on this machine.");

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
