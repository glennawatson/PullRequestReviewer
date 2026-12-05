// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using PullRequestReviewer.Configuration;
using Splat;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Helpers for tests that start the real app on real ports, with its settings in a temporary home folder.</summary>
internal static class RealServerHost
{
    /// <summary>Why tests that start the real app only run on Linux.</summary>
    internal const string LinuxOnly = "Settings come from $HOME/.config, and only Linux reads $HOME again every time, so the test can point it at a temporary folder.";

    /// <summary>Environment variable the .NET container images set.</summary>
    private const string ContainerVariable = "DOTNET_RUNNING_IN_CONTAINER";

    /// <summary>Home folder variable that decides where settings are read from.</summary>
    private const string HomeVariable = "HOME";

    /// <summary>Most seconds to wait for the app to answer.</summary>
    private const int StartSeconds = 30;

    /// <summary>Milliseconds between health checks.</summary>
    private const int PollMilliseconds = 100;

    /// <summary>Finds the web project, whose <c>wwwroot</c> holds the files the app serves; the test output has only their map.</summary>
    /// <returns>The web project folder.</returns>
    /// <exception cref="DirectoryNotFoundException">Thrown when no parent folder holds the web project.</exception>
    internal static string FindWebProject()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var project = Path.Combine(folder.FullName, "PullRequestReviewer.Web");
            if (Directory.Exists(Path.Combine(project, "wwwroot")))
            {
                return project;
            }
        }

        throw new DirectoryNotFoundException("The web project was not found above the test output.");
    }

    /// <summary>Gets the port a listener is bound to.</summary>
    /// <param name="listener">Started listener.</param>
    /// <returns>Port number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>Finds a port nothing is listening on.</summary>
    /// <returns>Port number.</returns>
    internal static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return Port(listener);
    }

    /// <summary>Waits until the owner page answers its health check with HTTP 200.</summary>
    /// <param name="ownerPort">Owner port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the app answers.</returns>
    internal static async Task WaitForHealthAsync(int ownerPort, CancellationToken cancellationToken)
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
    internal static async Task WithRedirectedHomeAsync(int ownerPort, int guestPort, string inContainer, Func<Task> body, CancellationToken cancellationToken)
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
