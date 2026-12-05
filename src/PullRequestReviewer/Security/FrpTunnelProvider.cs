// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.Security;

/// <summary>Exposes the local host through Fast Reverse Proxy (<c>frpc</c>) for self-hosted VPS or Pangolin setups.</summary>
[DebuggerDisplay("FrpTunnelProvider: Executable={_options.FrpClientExecutable}")]
public sealed class FrpTunnelProvider : IRemoteAccessProvider
{
    /// <summary>Standard Windows installation subpaths for <c>frpc.exe</c>.</summary>
    private static readonly string[] WindowsSubpaths =
    [
        @"frp\frpc.exe",
        @"scoop\shims\frpc.exe",
        @"Microsoft\WinGet\Links\frpc.exe",
    ];

    /// <summary>Tunnel options.</summary>
    private readonly TunnelOptions _options;

    /// <summary>Process runner.</summary>
    private readonly ICommandRunner _commandRunner;

    /// <summary>Initializes a new instance of the <see cref="FrpTunnelProvider"/> class.</summary>
    /// <param name="options">The tunnel configuration.</param>
    /// <param name="commandRunner">The cross-platform command runner.</param>
    public FrpTunnelProvider(TunnelOptions options, ICommandRunner commandRunner)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandRunner);
        _options = options;
        _commandRunner = commandRunner;
    }

    /// <inheritdoc/>
    public TunnelProviderKind Kind => TunnelProviderKind.Frp;

    /// <inheritdoc/>
    public string DisplayName => "frp Client (self-hosted VPS / Pangolin)";

    /// <inheritdoc/>
    public bool SupportsServerSentEvents => true;

    /// <inheritdoc/>
    public TunnelProviderAvailability CheckAvailability()
    {
        var resolved = TunnelExecutableLocator.TryResolveExecutable(_options.FrpClientExecutable, WindowsSubpaths);
        var hasConfig = !string.IsNullOrWhiteSpace(_options.FrpConfigPath) && File.Exists(_options.FrpConfigPath);
        var ready = resolved is not null && hasConfig;
        const string hint = "Install frpc and set Tunnel:FrpConfigPath to your frpc.toml file.";
        return new(Kind, DisplayName, ready, SupportsServerSentEvents, resolved, hint);
    }

    /// <inheritdoc/>
    public async Task<IRemoteAccessSession> OpenAsync(Uri localOrigin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(localOrigin);
        var binary = TunnelExecutableLocator.TryResolveExecutable(_options.FrpClientExecutable, WindowsSubpaths)
            ?? throw new InvalidOperationException("frpc binary was not found on this machine.");

        if (string.IsNullOrWhiteSpace(_options.FrpConfigPath) || !File.Exists(_options.FrpConfigPath))
        {
            throw new InvalidOperationException("TunnelOptions.FrpConfigPath must point to an existing frpc.toml file.");
        }

        ProcessTunnelSession? session = null;
        var process = await _commandRunner
            .StartLongRunningAsync(
                new(binary, ["-c", Path.GetFullPath(_options.FrpConfigPath)]),
                line => Volatile.Read(ref session)?.ObserveOutputLine(line),
                cancellationToken)
            .ConfigureAwait(false);

        session = new(process, _options.ConfiguredPublicUrl, afterStop: null);
        return session;
    }
}
