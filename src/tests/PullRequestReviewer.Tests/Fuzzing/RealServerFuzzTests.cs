// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CsCheck;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that send raw requests over real sockets to the real app, started the way a user starts it.</summary>
[DebuggerDisplay("RealServerFuzzTests")]
[NotInParallel]
public sealed class RealServerFuzzTests
{
    /// <summary>Requests sent to each started app.</summary>
    private const long Requests = 150;

    /// <summary>First status code that means the server failed.</summary>
    private const int FirstServerError = 500;

    /// <summary>Status the server itself sends for a request it cannot read, before the app sees it.</summary>
    private const int BadRequest = 400;

    /// <summary>Status the server itself sends for a request line naming an HTTP version it does not speak, before the app sees it.</summary>
    private const int HttpVersionNotSupported = 505;

    /// <summary>Missing content roots tried.</summary>
    private const long MissingRootCases = 20;

    /// <summary>Weight of a well-formed request against a raw one.</summary>
    private const int WellFormedWeight = 3;

    /// <summary>Weight of the normal Host header against one that does not decode.</summary>
    private const int NormalHostWeight = 4;

    /// <summary>Longest a failed start may take before it counts as having started.</summary>
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(30);

    /// <summary>Longest wait for one answer.</summary>
    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>Verifies starting the app the way a user does, with any content root that does not exist, stops at once with a clear error instead of serving.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task Main_MissingContentRoot_StopsAtOnce(CancellationToken cancellationToken) =>
        Gen.String.AlphaNumeric.SampleAsync(
            async name =>
            {
                var missing = Path.Combine(Path.GetTempPath(), $"prr-missing-root-{Guid.NewGuid():N}-{name}");
                try
                {
                    await Program.Main(["--contentRoot", missing]).WaitAsync(StartWait, cancellationToken);
                }
                catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException && ex.Message.Contains(missing, StringComparison.Ordinal))
                {
                    // The host names the missing folder, which is the clear error a user needs. .NET 10 and .NET 11 use different exception types.
                    return;
                }

                throw new InvalidDataException($"The app started with the missing content root {missing}");
            },
            iter: MissingRootCases,
            threads: 1);

    /// <summary>Verifies every request to the real app, inside and outside a container, gets an answer that is not a server error and carries the security headers.</summary>
    /// <param name="inContainer">Value of the container variable.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("false")]
    [Arguments("true")]
    public async Task RealServer_AnyRequest_AnswersSafely(string inContainer, CancellationToken cancellationToken)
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
            inContainer,
            async () =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                // Started from the build folder as `dotnet run` starts it, in Development with the app's own name, so the host finds the framework files.
                var running = Program.RunAsync(
                    ["--contentRoot", RealServerHost.FindWebProject(), "--environment", "Development", "--applicationName", typeof(Program).Assembly.GetName().Name!],
                    stop.Token);
                try
                {
                    await RealServerHost.WaitForHealthAsync(ownerPort, cancellationToken);

                    // Both home pages first, whatever the seed: drawing them builds the services a page needs, such as the GitHub client.
                    await SendAndCheckAsync(new(ownerPort, "GET", "/", string.Empty, string.Empty, string.Empty, WellFormed: true), cancellationToken);
                    await SendAndCheckAsync(new(guestPort, "GET", "/", string.Empty, string.Empty, string.Empty, WellFormed: true), cancellationToken);
                    await RequestGen(ownerPort, guestPort).SampleAsync(
                        async request => await SendAndCheckAsync(request, cancellationToken),
                        iter: Requests,
                        threads: 1);
                }
                finally
                {
                    await stop.CancelAsync();
                    await running;
                }
            },
            cancellationToken);
    }

    /// <summary>Builds the generator of raw requests.</summary>
    /// <param name="ownerPort">Owner port.</param>
    /// <param name="guestPort">Collaborator port.</param>
    /// <returns>The generator.</returns>
    private static Gen<RawRequest> RequestGen(int ownerPort, int guestPort)
    {
        var port = Gen.OneOf(ownerPort, guestPort);
        var host = Gen.Frequency((NormalHostWeight, Gen.Const(string.Empty)), (1, FuzzHttp.UndecodableHost));
        var wellFormed = Gen.Select(
            FuzzHttp.Method,
            FuzzHttp.Path,
            port,
            host,
            FuzzHttp.Origin,
            FuzzInputs.Text,
            static (method, path, p, h, origin, body) => new RawRequest(p, method, FuzzHttp.ToPath(path).ToUriComponent(), h, origin, body, WellFormed: true));
        var raw = Gen.Select(FuzzInputs.Text, FuzzInputs.Text, port, static (method, path, p) => new RawRequest(p, method, path, string.Empty, string.Empty, string.Empty, WellFormed: false));
        return Gen.Frequency((WellFormedWeight, wellFormed), (1, raw));
    }

    /// <summary>Sends one request and checks the answer.</summary>
    /// <param name="request">Request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the answer has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the answer is a server error or lacks the security headers.</exception>
    private static async Task SendAndCheckAsync(RawRequest request, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AnswerWait);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, request.Port, timeout.Token);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request.ToWire()), timeout.Token);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        var answer = await ReadHeadAsync(reader, timeout.Token);
        if (answer.Status is null)
        {
            // The server closed the connection without answering, which it does for requests it cannot read, including a
            // Host header whose international name does not decode. The next request checks it is still serving.
            return;
        }

        var refusedByServer = answer.Status is BadRequest or HttpVersionNotSupported;
        if (answer.Status >= FirstServerError && !refusedByServer)
        {
            throw new InvalidDataException($"Server error {answer.Status} for {request}");
        }

        // The server itself refuses a malformed request line before the app runs, so only requests the app sees carry its headers.
        if (request.WellFormed && !refusedByServer && (!answer.Headers.Contains("x-frame-options: deny") || !answer.Headers.Contains("content-security-policy:")))
        {
            throw new InvalidDataException($"Security headers missing from {answer.Status} for {request}: {string.Join(" | ", answer.Headers)}");
        }
    }

    /// <summary>Reads the status line and headers of an answer.</summary>
    /// <param name="reader">Answer reader.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The status, or <see langword="null"/> when the server closed without answering, and the lower-cased header lines.</returns>
    private static async Task<(int? Status, HashSet<string> Headers)> ReadHeadAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var headers = new HashSet<string>(StringComparer.Ordinal);
        string? statusLine;
        try
        {
            statusLine = await reader.ReadLineAsync(cancellationToken);
        }
        catch (IOException)
        {
            return (null, headers);
        }

        var parts = statusLine?.Split(' ');
        if (parts is not { Length: > 1 } || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var status))
        {
            return (null, headers);
        }

        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
        {
            _ = headers.Add(line.ToLowerInvariant());
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                _ = headers.Add($"{line[..colon].ToLowerInvariant()}:");
            }
        }

        return (status, headers);
    }

    /// <summary>One raw request.</summary>
    /// <param name="Port">Port it is sent to.</param>
    /// <param name="Method">Method text.</param>
    /// <param name="Target">Request target text.</param>
    /// <param name="Host">Host header as sent on the wire, or empty for the listener's own address.</param>
    /// <param name="Origin">Origin header, or empty for none.</param>
    /// <param name="Body">Body text.</param>
    /// <param name="WellFormed">Whether the request line is one the server passes to the app.</param>
    [DebuggerDisplay("{Method} {Target} on {Port}")]
    private sealed record RawRequest(int Port, string Method, string Target, string Host, string Origin, string Body, bool WellFormed)
    {
        /// <summary>Builds the bytes sent on the wire.</summary>
        /// <returns>The request text.</returns>
        public string ToWire()
        {
            var body = FuzzHttp.WellFormed(Body);
            var builder = new StringBuilder();
            _ = builder.Append(CultureInfo.InvariantCulture, $"{Method} {Target} HTTP/1.1\r\nHost: {(Host.Length == 0 ? $"127.0.0.1:{Port}" : Host)}\r\nConnection: close\r\n");
            if (Origin.Length > 0)
            {
                _ = builder.Append(CultureInfo.InvariantCulture, $"Origin: {Origin}\r\n");
            }

            _ = builder.Append(CultureInfo.InvariantCulture, $"Content-Type: application/x-www-form-urlencoded\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
            return builder.ToString();
        }
    }
}
