// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the dedicated guest interface over <c>ngrok http</c> with optional static domain and GitHub/Microsoft OAuth gating.</summary>
[DebuggerDisplay("NgrokTunnelProvider: Executable={_options.NgrokExecutable}")]
public sealed class NgrokTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for <c>ngrok.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"Microsoft\WinGet\Links\ngrok.exe",
        @"ngrok\ngrok.exe",
        @"Programs\ngrok\ngrok.exe",
        @"scoop\shims\ngrok.exe",
    ];

    /// <summary>Tunnel configuration.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Initializes a new instance of the <see cref="NgrokTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    public NgrokTunnelProvider(TunnelOptions options, ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.Ngrok;

    /// <inheritdoc/>
    public string DisplayName => string.IsNullOrWhiteSpace(_options.NgrokDomain)
        ? "ngrok HTTP Tunnel (free static URL & optional OAuth policy)"
        : $"ngrok HTTP Tunnel ({_options.NgrokDomain})";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <summary>Builds the <c>ngrok http</c> CLI invocation targeting <paramref name="guestOrigin"/>.</summary>
    /// <param name="binaryPath">Resolved path to <c>ngrok</c>.</param>
    /// <param name="guestOrigin">Dedicated local guest loopback origin.</param>
    /// <param name="options">Tunnel configuration.</param>
    /// <returns>The constructed <see cref="CommandRequest"/>.</returns>
    public static CommandRequest BuildCommand(string binaryPath, Uri guestOrigin, TunnelOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        ArgumentNullException.ThrowIfNull(guestOrigin);
        ArgumentNullException.ThrowIfNull(options);

        var targetUrl = guestOrigin.ToString().TrimEnd('/');
        var args = new List<string> { "http", targetUrl, "--log", "stdout" };

        if (!string.IsNullOrWhiteSpace(options.NgrokDomain))
        {
            args.Add("--url");
            args.Add(options.NgrokDomain.Trim());
        }

        if (!string.IsNullOrWhiteSpace(options.NgrokTrafficPolicyFile))
        {
            args.Add("--traffic-policy-file");
            args.Add(Path.GetFullPath(options.NgrokTrafficPolicyFile));
        }
        else if (!string.IsNullOrWhiteSpace(options.NgrokOAuthProvider))
        {
            args.Add("--oauth");
            args.Add(options.NgrokOAuthProvider.Trim());
            foreach (var email in options.AllowedEmails)
            {
                if (string.IsNullOrWhiteSpace(email))
                {
                    continue;
                }

                args.Add("--oauth-allow-email");
                args.Add(email.Trim());
            }
        }

        return new(binaryPath, args);
    }

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.NgrokExecutable, WindowsSubpaths);
        var hint = OperatingSystem.IsWindows()
            ? "Install with: winget install Ngrok.Ngrok (then run: ngrok config add-authtoken <token>)"
            : "Install ngrok from https://ngrok.com/download and configure your authtoken.";
        return new(Kind, DisplayName, resolved is not null, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.NgrokExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("ngrok CLI was not found on this machine.");

        var initialUrl = !string.IsNullOrWhiteSpace(_options.ConfiguredPublicUrl)
            ? _options.ConfiguredPublicUrl
            : NormalizeNgrokDomain(_options.NgrokDomain);

        ProcessTunnelSession? session = null;
        var process = await _commandRunner
            .StartLongRunningAsync(
                BuildCommand(binary, localOrigin, _options),
                line => Volatile.Read(ref session)?.ObserveOutputLine(line),
                cancellationToken)
            .ConfigureAwait(false);

        session = new(process, initialUrl, afterStop: null);
        return session;
    }

    /// <summary>Converts a bare <c>example.ngrok-free.dev</c> domain into an <c>https://</c> URL.</summary>
    /// <param name="domain">Input domain value.</param>
    /// <returns>Computed result value.</returns>
    private static string? NormalizeNgrokDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return null;
        }

        var trimmed = domain.Trim();
        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed}";
    }
}
