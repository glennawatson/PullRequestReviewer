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

/// <summary>Tests for the tunnel providers and <see cref="TunnelSessionHelpers"/>.</summary>
[DebuggerDisplay("TunnelProviderTests")]
public sealed class TunnelProviderTests
{
    /// <summary>Address the fake CLIs print.</summary>
    private const string AnnouncedUrl = "https://demo.example.com/";

    /// <summary>Configured public address.</summary>
    private const string ReviewsUrl = "https://reviews.example.com/";

    /// <summary>Milliseconds to wait for an announced address.</summary>
    private const int ShortWaitMilliseconds = 400;

    /// <summary>Port the collaborator listener uses in the tests.</summary>
    private const int GuestPort = 5181;

    /// <summary>Gets the collaborator origin the tunnels forward to.</summary>
    private static Uri Origin => new($"http://127.0.0.1:{GuestPort}");

    /// <summary>Gets a short wait for an announced address, so tests do not wait the full window.</summary>
    private static TimeSpan ShortWait => TimeSpan.FromMilliseconds(ShortWaitMilliseconds);

    /// <summary>Gets a cancel that comes before <see cref="ShortWait"/> ends.</summary>
    private static TimeSpan CancelSoon => ShortWait / ShortWaitMilliseconds;

    /// <summary>Verifies ngrok passes its domain and sign-in provider as options and its token only in the environment, and uses the domain as the address.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Ngrok_OptionsTokenAndDomain(CancellationToken cancellationToken)
    {
        var runner = new FakeProcessRunner();
        var provider = new NgrokTunnelProvider(runner);
        var settings = TunnelSettings.Default with { NgrokDomain = "reviews.ngrok.app", NgrokOAuthProvider = "github", NgrokAuthToken = " tok " };

        await using var session = await provider.StartAsync(Origin, settings, cancellationToken);
        var spec = runner.Invocations[^1];

        await Assert.That(string.Join(' ', spec.Arguments)).IsEqualTo($"http {GuestPort} --log stdout --url reviews.ngrok.app --oauth github");
        await Assert.That(spec.Environment!["NGROK_AUTHTOKEN"]).IsEqualTo("tok");
        await Assert.That(session.PublicUri?.AbsoluteUri).IsEqualTo("https://reviews.ngrok.app/");
        await Assert.That(NgrokTunnelProvider.BuildEnvironment(TunnelSettings.Default)).IsNull();
        await Assert.That(provider.BuildAuthorizeCommand(settings)).IsNull();
    }

    /// <summary>Verifies a named Cloudflare tunnel runs with its token in the environment and the configured address, and a quick tunnel limits sign-in to the listed emails.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Cloudflare_NamedAndQuickTunnels(CancellationToken cancellationToken)
    {
        var runner = new FakeProcessRunner(static (_, _) => new(0, string.Empty, string.Empty), [$"INF |  {AnnouncedUrl}  |"]);
        var provider = new CloudflareTunnelProvider(runner);
        var named = TunnelSettings.Default with { CloudflareTunnelToken = "abc", PublicBaseUrl = "reviews.example.com" };
        var quick = TunnelSettings.Default with { CloudflareAllowedEmails = ["dev@example.com", " "] };

        await using (var session = await provider.StartAsync(Origin, named, cancellationToken))
        {
            await Assert.That(session.PublicUri?.AbsoluteUri).IsEqualTo(ReviewsUrl);
            await Assert.That(runner.Invocations[^1].Environment!["TUNNEL_TOKEN"]).IsEqualTo("abc");
            await Assert.That(runner.Invocations[^1].Arguments).IsEquivalentTo(["tunnel", "--no-autoupdate", "run"]);
        }

        await using var quickSession = await provider.StartAsync(Origin, quick, cancellationToken);

        await Assert.That(quickSession.PublicUri?.AbsoluteUri).IsEqualTo(AnnouncedUrl);
        await Assert.That(string.Join(' ', runner.Invocations[^1].Arguments)).EndsWith("--allowed-mail dev@example.com");
        await Assert.That(runner.Invocations[^1].Environment).IsNull();
        await Assert.That(provider.BuildAuthorizeCommand(quick)!.Arguments).IsEquivalentTo(["tunnel", "login"]);
    }

    /// <summary>Verifies each Dev Tunnels sign-in mode adds the right options, and sign-in can use GitHub or a Microsoft account.</summary>
    /// <param name="mode">Sign-in mode.</param>
    /// <param name="expected">Expected argument text.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(DevTunnelAuthMode.AnonymousWithAppInvite, "host -p 5181 --allow-anonymous")]
    [Arguments(DevTunnelAuthMode.OrganizationOAuth, "host -p 5181 --org reactiveui")]
    [Arguments(DevTunnelAuthMode.OwnerOAuthOnly, "host -p 5181")]
    public async Task DevTunnel_ModesAndSignIn(DevTunnelAuthMode mode, string expected)
    {
        var provider = new DevTunnelProvider(new FakeProcessRunner());
        var settings = TunnelSettings.Default with { DevTunnelAuth = mode, DevTunnelOrganization = "reactiveui" };

        await Assert.That(string.Join(' ', DevTunnelProvider.BuildArguments(Origin, settings))).IsEqualTo(expected);
        await Assert.That(provider.BuildAuthorizeCommand(settings with { DevTunnelUseGitHubLogin = true })!.Arguments).Contains("-g");
        await Assert.That(provider.BuildAuthorizeCommand(settings with { DevTunnelUseGitHubLogin = false })!.Arguments).DoesNotContain("-g");
    }

    /// <summary>Verifies Dev Tunnels and Tailscale start their CLIs and pick up the announced or configured address.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DevTunnelAndTailscale_Start(CancellationToken cancellationToken)
    {
        var runner = new FakeProcessRunner(static (_, _) => new(0, string.Empty, string.Empty), [$"Connect via browser: {AnnouncedUrl}"]);

        await using (var dev = await new DevTunnelProvider(runner).StartAsync(Origin, TunnelSettings.Default, cancellationToken))
        {
            await Assert.That(dev.PublicUri?.AbsoluteUri).IsEqualTo(AnnouncedUrl);
        }

        var serve = new TailscaleTunnelProvider(runner, publicFunnel: false);
        var funnel = new TailscaleTunnelProvider(runner, publicFunnel: true);
        await using (var serveSession = await serve.StartAsync(Origin, TunnelSettings.Default with { PublicBaseUrl = "https://box.tail.ts.net" }, cancellationToken))
        {
            await Assert.That(serveSession.PublicUri?.AbsoluteUri).IsEqualTo("https://box.tail.ts.net/");
            await Assert.That(runner.Invocations[^1].Arguments).IsEquivalentTo(["serve", $"{GuestPort}"]);
        }

        await using var funnelSession = await funnel.StartAsync(Origin, TunnelSettings.Default, cancellationToken);

        await Assert.That(runner.Invocations[^1].Arguments[0]).IsEqualTo("funnel");
        await Assert.That(serve.Kind).IsEqualTo(TunnelKind.TailscaleServe);
        await Assert.That(funnel.Kind).IsEqualTo(TunnelKind.TailscaleFunnel);
        await Assert.That(serve.DisplayName).IsNotEqualTo(funnel.DisplayName);
        await Assert.That(funnel.BuildAuthorizeCommand(TunnelSettings.Default)!.Arguments).IsEquivalentTo(["login"]);
    }

    /// <summary>Verifies the manual tunnel uses the configured address, or the local one, and can be disposed twice.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Manual_UsesConfiguredOrLocalAddress(CancellationToken cancellationToken)
    {
        var provider = new ManualTunnelProvider();
        var configured = await provider.StartAsync(Origin, TunnelSettings.Default with { PublicBaseUrl = ReviewsUrl }, cancellationToken);
        await using var local = await provider.StartAsync(Origin, TunnelSettings.Default, cancellationToken);
        var lines = new List<string>();
        bool? active = null;
        using (configured.Logs.Subscribe(lines.Add))
        using (configured.IsActive.Subscribe(value => active = value))
        {
            await Assert.That(configured.Kind).IsEqualTo(TunnelKind.Manual);
            await Assert.That(configured.PublicUri?.AbsoluteUri).IsEqualTo(ReviewsUrl);
            await Assert.That(lines[0]).Contains("ready");
            await configured.DisposeAsync();
            await Assert.That(active).IsFalse();
        }

        await configured.DisposeAsync();
        await Assert.That(local.PublicUri).IsEqualTo(Origin);
        await Assert.That(provider.IsInstalled(TunnelSettings.Default)).IsTrue();
        await Assert.That(provider.BuildAuthorizeCommand(TunnelSettings.Default)).IsNull();
        await Assert.That(provider.SupportsPersistentUrl).IsTrue();
        await Assert.That(provider.RequiresAccount).IsFalse();
    }

    /// <summary>Verifies a CLI that prints no address in time still gives a running session with no address, and the session can be disposed twice.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartCliTunnel_NoAddress_TimesOutWithoutAddress(CancellationToken cancellationToken)
    {
        var session = await TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.DevTunnel, new FakeProcessRunner(), new("devtunnel", []), knownPublicUri: null, ShortWait, cancellationToken);
        bool? active = null;
        using (session.IsActive.Subscribe(value => active = value))
        {
            await Assert.That(session.PublicUri).IsNull();
            await Assert.That(session.Kind).IsEqualTo(TunnelKind.DevTunnel);
            await session.DisposeAsync();
        }

        await session.DisposeAsync();
        await Assert.That(active).IsFalse();
    }

    /// <summary>Verifies a CLI that exits before printing an address fails the start, and a caller cancel is passed on.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StartCliTunnel_ExitOrCancel_Throws(CancellationToken cancellationToken)
    {
        var exited = new StartedProcessRunner(hasExited: true);
        var running = new StartedProcessRunner(hasExited: false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(CancelSoon);

        var spec = new ProcessSpec("ngrok", []);

        await Assert.That(async () => await TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.Ngrok, exited, spec, null, ShortWait, cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(exited.Disposed).IsTrue();
        await Assert.That(async () => await TunnelSessionHelpers.StartCliTunnelAsync(TunnelKind.Ngrok, running, spec, null, TimeSpan.FromMinutes(1), cts.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Verifies configured addresses get https:// added, keep http://, and blanks or invalid text give nothing.</summary>
    /// <param name="raw">Configured text.</param>
    /// <param name="expected">Expected address.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, null)]
    [Arguments(" ", null)]
    [Arguments("reviews.example.com", "https://reviews.example.com/")]
    [Arguments("http://127.0.0.1:5181", "http://127.0.0.1:5181/")]
    [Arguments("HTTPS://Reviews.Example.com", "https://reviews.example.com/")]
    [Arguments("https://exa mple.com:99999", null)]
    public async Task TryParseConfiguredUri_Shapes(string? raw, string? expected) =>
        await Assert.That(TunnelSessionHelpers.TryParseConfiguredUri(raw)?.ToString()).IsEqualTo(expected);

    /// <summary>A runner whose started process is already running or has already exited, and prints nothing.</summary>
    /// <param name="hasExited">Whether the started process has exited.</param>
    [DebuggerDisplay("StartedProcessRunner")]
    private sealed class StartedProcessRunner(bool hasExited) : IProcessRunner, IRunningProcess
    {
        /// <summary>Gets a value indicating whether the process was disposed.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc />
        public bool HasExited => hasExited;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<ProcessResult> RunAsync(ProcessSpec spec, IObserver<string>? outputObserver, CancellationToken cancellationToken) =>
            Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<IRunningProcess> StartAsync(ProcessSpec spec, IObserver<string> outputObserver, CancellationToken cancellationToken) =>
            Task.FromResult<IRunningProcess>(this);

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask StopAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
