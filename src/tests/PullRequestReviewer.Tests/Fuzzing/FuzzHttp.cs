// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.AspNetCore.Http;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Generators for HTTP requests a browser, a tunnel or an attacker could send.</summary>
[DebuggerDisplay("FuzzHttp")]
internal static class FuzzHttp
{
    /// <summary>Weight for values the app knows about, against random text.</summary>
    private const int Known = 5;

    /// <summary>Weight for a request without a session cookie.</summary>
    private const int NoCookie = 3;

    /// <summary>A port the app does not listen on.</summary>
    private const int OtherPort = 8080;

    /// <summary>Paths the app serves, guards or refuses.</summary>
    private static readonly string[] Paths =
    [
        "/", "/admin", "/admin/", "/invite", "/invite.js", "/auth/redeem", "/auth/logout", "/api/reviews", "/api/admin/status", "/api/admin",
        "/_blazor", "/_blazor/negotiate", "/_framework/blazor.web.js", "/app.css", "/favicon.svg", "/favicon.ico", "/apple-touch-icon.png", "/healthz",
        "/missing", "/ADMIN", "/%61dmin", "//admin", "/admin/../invite",
    ];

    /// <summary>
    /// Host header values, as sent on the wire, whose international name does not decode. ASP.NET Core cannot read them
    /// while it sets up the request, so the server closes the connection before the app runs. The last one is the host a
    /// fuzz seed found.
    /// </summary>
    private static readonly string[] UndecodableHosts = ["xn--a--b", "xn--", "xn--zz", new HostString("日本--podman--restricted").ToUriComponent()];

    /// <summary>Host header values, local and public, and names that do not decode.</summary>
    private static readonly string[] Hosts =
    [
        "127.0.0.1", "127.0.0.1:5180", "localhost", "localhost:5181", "[::1]", "::1", "reviews.example.com", "demo.trycloudflare.com", "evil.example", string.Empty,
        .. UndecodableHosts,
    ];

    /// <summary>Origin header values a browser or an attacker could send, where empty means no header.</summary>
    private static readonly string[] Origins =
    [
        string.Empty, "null", "http://127.0.0.1:5180", "http://127.0.0.1:5181", "http://localhost:5181", "https://reviews.example.com", "https://demo.trycloudflare.com",
        "https://evil.example", "http://[::1]:5180", "http://127.0.0.1:9999",
    ];

    /// <summary>Gets an HTTP method.</summary>
    public static Gen<string> Method { get; } = Gen.OneOf("GET", "POST", "PUT", "DELETE", "HEAD", "OPTIONS", "PATCH");

    /// <summary>Gets a request path the app serves, guards or refuses, or one built from fuzz text.</summary>
    public static Gen<string> Path { get; } = Gen.Frequency((Known, Gen.OneOf(Paths)), (1, FuzzInputs.Text.Select(static t => $"/{t}")));

    /// <summary>Gets a Host header value, as sent on the wire, whose international name does not decode.</summary>
    public static Gen<string> UndecodableHost { get; } = Gen.OneOf(UndecodableHosts);

    /// <summary>Gets a Host header value.</summary>
    public static Gen<string> Host { get; } = Gen.Frequency((Known, Gen.OneOf(Hosts)), (1, FuzzInputs.Text));

    /// <summary>Gets an Origin header value, where empty means no header.</summary>
    public static Gen<string> Origin { get; } = Gen.Frequency((Known, Gen.OneOf(Origins)), (1, FuzzInputs.Text));

    /// <summary>Gets a local port: the owner listener, the collaborator listener or neither.</summary>
    public static Gen<int> Port { get; } = Gen.OneOf(ReviewerSettings.DefaultListenPort, ReviewerSettings.DefaultGuestListenPort, OtherPort);

    /// <summary>Gets an HTTP context with a fuzzed method, path, host, port, client address, headers and session cookie.</summary>
    public static Gen<HttpContext> Context { get; } = Gen.Select(
        Method,
        Path,
        Host,
        Port,
        Gen.OneOf((string?)"127.0.0.1", "::1", "10.0.0.7", "203.0.113.9", null),
        Origin,
        Gen.OneOf((string?)null, "reviews.example.com", "evil.example, reviews.example.com", string.Empty),
        Gen.OneOf((string?)null, "198.51.100.4", "1.2.3.4, 5.6.7.8", "garbage"),
        Gen.Frequency((NoCookie, Gen.Const((string?)null)), (1, FuzzInputs.Text.Select(static t => (string?)t)), (1, Gen.Const((string?)"prr_session_value"))),
        static (method, path, host, port, remote, origin, forwardedHost, forwardedFor, cookie) =>
            (HttpContext)Build(new(method, path, host, port, remote, origin, forwardedHost, forwardedFor, cookie)));

    /// <summary>Builds a request path from generated text, escaping what a path cannot hold.</summary>
    /// <param name="path">Generated path text.</param>
    /// <returns>The path.</returns>
    internal static PathString ToPath(string path) => new(Uri.EscapeDataString(WellFormed(path)).Replace("%2F", "/", StringComparison.Ordinal));

    /// <summary>Builds a host header value, falling back to a public name when the text is not a name a client could send.</summary>
    /// <param name="host">Generated host text.</param>
    /// <returns>The host value.</returns>
    internal static HostString ToHost(string host)
    {
        try
        {
            // Converting to the wire form is where a bad international name throws, so do it here once. A real server
            // refuses a Host header that does not parse as part of an address before the app sees it.
            var value = new HostString(host);
            var wire = value.ToUriComponent();

            // The host reads the header back from its wire form and decodes any international name in it. A name that
            // does not decode makes a real server close the connection before the app runs, and the in-process test server
            // never answers it at all.
            var name = new HostString(wire).Host;
            if (name.Contains("xn--", StringComparison.Ordinal))
            {
                _ = new IdnMapping().GetUnicode(name);
            }

            return Uri.TryCreate($"http://{wire}/", UriKind.Absolute, out _) ? value : new("evil.example");
        }
        catch (ArgumentException)
        {
            return new("evil.example");
        }
    }

    /// <summary>Replaces lone surrogate characters, which no real request can carry, so the text can be escaped.</summary>
    /// <param name="text">Generated text.</param>
    /// <returns>The text with each lone surrogate replaced.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string WellFormed(string text) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));

    /// <summary>Builds one request context.</summary>
    /// <param name="shape">The request's parts.</param>
    /// <returns>The context.</returns>
    private static DefaultHttpContext Build(RequestShape shape)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = shape.Method;
        context.Request.Scheme = "http";
        context.Request.Path = ToPath(shape.Path);
        context.Request.Host = ToHost(shape.Host);
        context.Connection.LocalPort = shape.Port;
        context.Connection.RemoteIpAddress = shape.Remote is null ? null : IPAddress.Parse(shape.Remote);
        if (shape.Origin.Length > 0)
        {
            context.Request.Headers.Origin = shape.Origin;
        }

        if (shape.ForwardedHost is not null)
        {
            context.Request.Headers["X-Forwarded-Host"] = shape.ForwardedHost;
        }

        if (shape.ForwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = shape.ForwardedFor;
            context.Request.Headers["Cf-Connecting-Ip"] = shape.ForwardedFor;
        }

        if (shape.Cookie is not null)
        {
            context.Request.Headers.Cookie = $"{RequestAccessHelpers.SessionCookieName}={Uri.EscapeDataString(WellFormed(shape.Cookie))}";
        }

        return context;
    }

    /// <summary>The parts of one generated request.</summary>
    /// <param name="Method">HTTP method.</param>
    /// <param name="Path">Request path.</param>
    /// <param name="Host">Host header.</param>
    /// <param name="Port">Local port the request arrived on.</param>
    /// <param name="Remote">Client address, or <see langword="null"/>.</param>
    /// <param name="Origin">Origin header, or empty for none.</param>
    /// <param name="ForwardedHost">X-Forwarded-Host header, or <see langword="null"/>.</param>
    /// <param name="ForwardedFor">X-Forwarded-For header, or <see langword="null"/>.</param>
    /// <param name="Cookie">Session cookie value, or <see langword="null"/>.</param>
    [DebuggerDisplay("{Method} {Path}")]
    private sealed record RequestShape(string Method, string Path, string Host, int Port, string? Remote, string Origin, string? ForwardedHost, string? ForwardedFor, string? Cookie);
}
