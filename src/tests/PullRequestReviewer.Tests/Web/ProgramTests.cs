// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web;
using Splat;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for the web app's start-up in <see cref="Program"/>.</summary>
[DebuggerDisplay("ProgramTests")]
public sealed class ProgramTests
{
    /// <summary>Minutes before pooled GitHub connections recycle.</summary>
    private const int PooledConnectionMinutes = 5;

    /// <summary>Longest wait for the server to answer or close one raw request.</summary>
    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Verifies the real entry point reads its settings from the home folder, sets up both listeners (on loopback, or on
    /// every interface inside a container), and fails start-up clearly when a port is already taken.
    /// </summary>
    /// <param name="inContainer">Value of the container variable.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("false")]
    [Arguments("true")]
    [NotInParallel]
    public async Task Main_PortsInUse_FailsStartup(string inContainer, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip.Test(RealServerHost.LinuxOnly);
            return;
        }

        using var owner = new TcpListener(IPAddress.Any, 0);
        using var guest = new TcpListener(IPAddress.Any, 0);
        owner.Start();
        guest.Start();

        await RealServerHost.WithRedirectedHomeAsync(
            RealServerHost.Port(owner),
            RealServerHost.Port(guest),
            inContainer,
            static async () => await Assert.That(static async () => await Program.Main([])).Throws<IOException>(),
            cancellationToken);
    }

    /// <summary>Verifies the app answers on the owner port once started and stops cleanly when cancelled.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel]
    public async Task RunAsync_FreePorts_ServesAndStops(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip.Test(RealServerHost.LinuxOnly);
            return;
        }

        var ownerPort = RealServerHost.FreePort();
        var guestPort = RealServerHost.FreePort();
        await RealServerHost.WithRedirectedHomeAsync(
            ownerPort,
            guestPort,
            "false",
            async () =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var running = Program.RunAsync([], stop.Token);
                await RealServerHost.WaitForHealthAsync(ownerPort, cancellationToken);
                await stop.CancelAsync();
                await running;
                await Assert.That(running.IsCompletedSuccessfully).IsTrue();
            },
            cancellationToken);
    }

    /// <summary>
    /// Verifies a Host header whose international name does not decode never reaches the app on either port, and the
    /// server keeps serving afterwards. The fuzz tests found the last host: ASP.NET Core cannot read it while it sets up
    /// the request, so the server closes the connection.
    /// </summary>
    /// <param name="host">Host name, converted to its wire form before it is sent.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("xn--a--b")]
    [Arguments("xn--")]
    [Arguments("日本--podman--restricted")]
    [NotInParallel]
    public async Task RunAsync_HostThatDoesNotDecode_IsRefusedAndServingContinues(string host, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip.Test(RealServerHost.LinuxOnly);
            return;
        }

        var ownerPort = RealServerHost.FreePort();
        var guestPort = RealServerHost.FreePort();
        var wireHost = new HostString(host).ToUriComponent();
        var ownerReply = string.Empty;
        var guestReply = string.Empty;
        await RealServerHost.WithRedirectedHomeAsync(
            ownerPort,
            guestPort,
            "false",
            async () =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var running = Program.RunAsync([], stop.Token);
                try
                {
                    await RealServerHost.WaitForHealthAsync(ownerPort, cancellationToken);
                    ownerReply = await SendRawAsync(ownerPort, wireHost, cancellationToken);
                    guestReply = await SendRawAsync(guestPort, wireHost, cancellationToken);
                    await RealServerHost.WaitForHealthAsync(ownerPort, cancellationToken);
                }
                finally
                {
                    await stop.CancelAsync();
                    await running;
                }
            },
            cancellationToken);

        await Assert.That(ownerReply).IsEmpty();
        await Assert.That(guestReply).IsEmpty();
    }

    /// <summary>Verifies the app's GitHub client sends the saved token.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel(nameof(WebAppHarness))]
    public async Task Services_GitHubClient_SendsSavedToken(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var repository = await harness.Services.GetRequiredService<IGitHubApi>().GetRepositoryAsync("reactiveui", "ReactiveUI", cancellationToken);

        await Assert.That(repository.FullName).IsEqualTo("reactiveui/ReactiveUI");
    }

    /// <summary>Verifies the app talks to GitHub through a pooled handler that recycles connections.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel(nameof(WebAppHarness))]
    public async Task Services_DefaultGitHubHandler_RecyclesConnections()
    {
        var previousLocator = AppLocator.GetLocator();
        var settingsPath = Path.Combine(Path.GetTempPath(), $"prr-program-{Guid.NewGuid():N}.json");
        try
        {
            using var store = new ReviewerSettingsStore(ReviewerSettings.Default, settingsPath);
            using var inviteGate = new InviteGate(TimeProvider.System);
            using var auditLog = new SecurityAuditLog(TimeProvider.System);
            var builder = WebApplication.CreateBuilder();
            Program.ConfigureHost(builder, store, inviteGate, auditLog);
            await using var app = builder.Build();

            var handler = app.Services.GetRequiredService<HttpMessageHandler>();

            await Assert.That(((SocketsHttpHandler)handler).PooledConnectionLifetime).IsEqualTo(TimeSpan.FromMinutes(PooledConnectionMinutes));
        }
        finally
        {
            AppLocator.SetLocator(previousLocator);
            File.Delete(settingsPath);
        }
    }

    /// <summary>Sends a health check with <paramref name="host"/> as its Host header and reads everything the server sends back.</summary>
    /// <param name="port">Port to send to.</param>
    /// <param name="host">Host header as sent on the wire.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The raw reply, which is empty when the server closed the connection without answering.</returns>
    private static async Task<string> SendRawAsync(int port, string host, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AnswerWait);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET /healthz HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n"), timeout.Token);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        try
        {
            return await reader.ReadToEndAsync(timeout.Token);
        }
        catch (IOException)
        {
            // A reset connection is a refusal too.
            return string.Empty;
        }
    }
}
