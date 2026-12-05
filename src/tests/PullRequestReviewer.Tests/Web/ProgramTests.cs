// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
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
}
