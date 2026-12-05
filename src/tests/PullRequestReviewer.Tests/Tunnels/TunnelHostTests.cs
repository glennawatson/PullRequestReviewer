// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Tests.Tunnels;

/// <summary>Tests for <see cref="TunnelHost"/>.</summary>
[DebuggerDisplay("TunnelHostTests")]
public sealed class TunnelHostTests : IDisposable
{
    /// <summary>Settings file for the test.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-host-{Guid.NewGuid():N}.json");

    /// <summary>Gets an explicit collaborator origin.</summary>
    private static Uri GuestOrigin => new("http://127.0.0.1:6100");

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => File.Delete(_settingsPath);

    /// <summary>Verifies every built-in provider is described, sorted by kind.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetProviders_DescribesEveryProvider()
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        await using var host = new TunnelHost(store, new FakeProcessRunner());

        var providers = host.GetProviders();

        await Assert.That(providers.Count).IsEqualTo(Enum.GetValues<TunnelKind>().Length);
        await Assert.That(providers[0].Kind).IsEqualTo(TunnelKind.Manual);
        await Assert.That(host.GuestOrigin).IsEqualTo(TunnelHost.BuildGuestOrigin(store.Current));
    }

    /// <summary>Verifies starting a second tunnel replaces the first, a tunnel with no address says so, logs are forwarded, and stopping closes it.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAndStop_ReplacesSessionAndReportsStatus(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { Tunnel = TunnelSettings.Default with { Provider = TunnelKind.Manual } }, _settingsPath);
        await using var host = new TunnelHost(store, new FakeProcessRunner(), [new ManualTunnelProvider(), new NoAddressProvider()], GuestOrigin);
        var lines = new List<string>();
        using var subscription = host.Logs.Subscribe(lines.Add);

        var manual = await host.StartAsync(kindOverride: null, cancellationToken);
        var noAddress = await host.StartAsync(TunnelKind.Ngrok, cancellationToken);

        await Assert.That(manual.PublicUri).IsEqualTo(GuestOrigin);
        await Assert.That(noAddress.PublicUri).IsNull();
        await Assert.That(noAddress.Message).EndsWith(".");
        await Assert.That(host.Current).IsEqualTo(noAddress);
        await Assert.That(lines).Contains("Manual tunnel mode ready at http://127.0.0.1:6100/");

        var closed = await host.StopAsync(cancellationToken);

        await Assert.That(closed.IsOpen).IsFalse();
    }

    /// <summary>Verifies an unregistered provider and a provider without a sign-in command are refused, and sign-in runs the provider's command.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartAndAuthorize_UnknownOrUnsupported_Throw(CancellationToken cancellationToken)
    {
        var runner = new FakeProcessRunner();
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        await using var host = new TunnelHost(store, runner, [new ManualTunnelProvider(), new CloudflareTunnelProvider(runner)]);

        await Assert.That(async () => await host.StartAsync(TunnelKind.Ngrok, cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(async () => await host.AuthorizeProviderAsync(TunnelKind.Manual, cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(async () => await host.AuthorizeProviderAsync(TunnelKind.Ngrok, cancellationToken)).Throws<InvalidOperationException>();

        var result = await host.AuthorizeProviderAsync(TunnelKind.Cloudflare, cancellationToken);

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(runner.Invocations[^1].Arguments).IsEquivalentTo(["tunnel", "login"]);
    }

    /// <summary>Verifies disposing closes an open tunnel, a second dispose is safe, and the host refuses work afterwards.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DisposeAsync_ClosesAndRefusesWork(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        var host = new TunnelHost(store, new FakeProcessRunner(), [new ManualTunnelProvider()], GuestOrigin);
        _ = await host.StartAsync(TunnelKind.Manual, cancellationToken);

        await host.DisposeAsync();
        await host.DisposeAsync();

        await Assert.That(async () => await host.StartAsync(null, cancellationToken)).Throws<ObjectDisposedException>();
        await Assert.That(async () => await host.StopAsync(cancellationToken)).Throws<ObjectDisposedException>();
        await Assert.That(async () => await host.AuthorizeProviderAsync(TunnelKind.Manual, cancellationToken)).Throws<ObjectDisposedException>();
    }

    /// <summary>A provider whose session has no public address.</summary>
    [DebuggerDisplay("NoAddressProvider")]
    private sealed class NoAddressProvider : ITunnelProvider
    {
        /// <summary>Milliseconds to wait for an address that never comes.</summary>
        private const int NoAddressWaitMilliseconds = 200;

        /// <inheritdoc />
        public TunnelKind Kind => TunnelKind.Ngrok;

        /// <inheritdoc />
        public string DisplayName => "No address";

        /// <inheritdoc />
        public bool SupportsPersistentUrl => false;

        /// <inheritdoc />
        public bool RequiresAccount => false;

        /// <summary>Gets how long to wait for an address.</summary>
        private static TimeSpan NoAddressWait => TimeSpan.FromMilliseconds(NoAddressWaitMilliseconds);

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsInstalled(TunnelSettings settings) => true;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ProcessSpec? BuildAuthorizeCommand(TunnelSettings settings) => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<ITunnelSession> StartAsync(Uri localOrigin, TunnelSettings settings, CancellationToken cancellationToken) =>
            TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.Ngrok, new FakeProcessRunner(), new("ngrok", []), knownPublicUri: null, NoAddressWait, cancellationToken);
    }
}
