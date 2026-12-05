// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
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
    /// <summary>Environment variable the .NET container images set.</summary>
    private const string ContainerVariable = "DOTNET_RUNNING_IN_CONTAINER";

    /// <summary>Home folder variable that decides where settings are read from.</summary>
    private const string HomeVariable = "HOME";

    /// <summary>Why the start-up tests only run on Linux.</summary>
    private const string LinuxOnly = "Settings come from $HOME/.config, and only Linux reads $HOME again every time, so the test can point it at a temporary folder.";

    /// <summary>Most seconds to wait for the app to answer.</summary>
    private const int StartSeconds = 30;

    /// <summary>Milliseconds between health checks.</summary>
    private const int PollMilliseconds = 100;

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
            Skip.Test(LinuxOnly);
            return;
        }

        using var owner = new TcpListener(IPAddress.Any, 0);
        using var guest = new TcpListener(IPAddress.Any, 0);
        owner.Start();
        guest.Start();

        await WithRedirectedHomeAsync(
            Port(owner),
            Port(guest),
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
            Skip.Test(LinuxOnly);
            return;
        }

        var ownerPort = FreePort();
        var guestPort = FreePort();
        await WithRedirectedHomeAsync(
            ownerPort,
            guestPort,
            "false",
            async () =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var running = Program.RunAsync([], stop.Token);
                await WaitForHealthAsync(ownerPort, cancellationToken);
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

    /// <summary>Gets the port a listener is bound to.</summary>
    /// <param name="listener">Started listener.</param>
    /// <returns>Port number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>Finds a port nothing is listening on.</summary>
    /// <returns>Port number.</returns>
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return Port(listener);
    }

    /// <summary>Waits until the owner page answers its health check with HTTP 200.</summary>
    /// <param name="ownerPort">Owner port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the app answers.</returns>
    private static async Task WaitForHealthAsync(int ownerPort, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(StartSeconds));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
        while (await timer.WaitForNextTickAsync(timeout.Token))
        {
            try
            {
                // A plain request on a socket, so no proxy setting can send it off this machine.
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, ownerPort, timeout.Token);
                var stream = tcp.GetStream();
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET /healthz HTTP/1.1\r\nHost: 127.0.0.1:{ownerPort}\r\nConnection: close\r\n\r\n"), timeout.Token);
                using var reader = new StreamReader(stream, Encoding.ASCII);
                var statusLine = await reader.ReadLineAsync(timeout.Token);
                if (statusLine is not null && statusLine.Contains(" 200 ", StringComparison.Ordinal))
                {
                    return;
                }
            }
            catch (SocketException)
            {
                // Not listening yet.
            }
        }
    }

    /// <summary>Runs <paramref name="body"/> with $HOME pointing at a temporary folder holding settings for the given ports, then puts everything back.</summary>
    /// <param name="ownerPort">Owner port to save.</param>
    /// <param name="guestPort">Collaborator port to save.</param>
    /// <param name="inContainer">Value of the container variable.</param>
    /// <param name="body">Test body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the body.</returns>
    private static async Task WithRedirectedHomeAsync(int ownerPort, int guestPort, string inContainer, Func<Task> body, CancellationToken cancellationToken)
    {
        var home = Directory.CreateTempSubdirectory("prr-home-").FullName;
        var previousHome = Environment.GetEnvironmentVariable(HomeVariable);
        var previousContainer = Environment.GetEnvironmentVariable(ContainerVariable);
        var previousLocator = AppLocator.GetLocator();
        try
        {
            Environment.SetEnvironmentVariable(HomeVariable, home);
            Environment.SetEnvironmentVariable(ContainerVariable, inContainer);
            var settings = ReviewerSettings.Default with { ListenPort = ownerPort, GuestListenPort = guestPort, GitHubToken = "test-token" };
            using (var store = new ReviewerSettingsStore(settings, Path.Combine(ReviewerSettingsStore.GetConfigDirectory(isWindows: false), "settings.json")))
            {
                _ = await store.SaveAsync(settings, cancellationToken);
            }

            await body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(HomeVariable, previousHome);
            Environment.SetEnvironmentVariable(ContainerVariable, previousContainer);
            AppLocator.SetLocator(previousLocator);
            Directory.Delete(home, recursive: true);
        }
    }
}
