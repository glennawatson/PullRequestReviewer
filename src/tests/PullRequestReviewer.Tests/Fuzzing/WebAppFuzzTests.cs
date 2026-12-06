// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Nodes;
using CsCheck;
using Microsoft.AspNetCore.Http;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that send any request a browser, a tunnel or an attacker could send through the real web pipeline.</summary>
[DebuggerDisplay("WebAppFuzzTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class WebAppFuzzTests
{
    /// <summary>Sequences tried. Each one starts the whole app, so keep this modest.</summary>
    private const long Sequences = 40;

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 14;

    /// <summary>First status code that means the server failed.</summary>
    private const int FirstServerError = 500;

    /// <summary>Weight of a request step against an invite step.</summary>
    private const int RequestWeight = 6;

    /// <summary>Highest pull request number tried.</summary>
    private const int MaxPullNumber = 100;

    /// <summary>Longest one sequence may take. A sequence normally takes well under a second.</summary>
    private static readonly TimeSpan SequenceLimit = TimeSpan.FromSeconds(30);

    /// <summary>Routes the app serves, with the method a browser or script uses for each.</summary>
    private static readonly (string Method, string Path)[] Routes =
    [
        ("GET", "/"), ("GET", "/admin"), ("GET", "/invite"), ("GET", "/healthz"), ("POST", "/auth/redeem"), ("POST", "/auth/logout"), ("POST", "/api/reviews"),
        ("GET", "/api/admin/status"), ("GET", "/_framework/blazor.web.js"), ("HEAD", "/_framework/blazor.web.js"),
    ];

    /// <summary>Paths only the owner may use.</summary>
    private static readonly string[] OwnerOnlyPaths = ["/admin", "/api/admin/status"];

    /// <summary>What one step of a sequence does.</summary>
    private enum StepKind
    {
        /// <summary>Send a request.</summary>
        Request = 0,

        /// <summary>Mint an invite and redeem it, keeping the session cookie.</summary>
        SignIn = 1,

        /// <summary>Revoke every invite.</summary>
        RevokeAll = 2,
    }

    /// <summary>How the request body is built.</summary>
    private enum BodyKind
    {
        /// <summary>No body.</summary>
        None = 0,

        /// <summary>A sign-in form with the last minted token.</summary>
        MintedToken = 1,

        /// <summary>A sign-in form with any text.</summary>
        AnyToken = 2,

        /// <summary>A review request for an allowed pull request.</summary>
        AllowedReview = 3,

        /// <summary>A review request with any values.</summary>
        AnyReview = 4,

        /// <summary>Text that is not JSON or a form.</summary>
        Garbage = 5,
    }

    /// <summary>Which session cookie the request carries.</summary>
    private enum CookieKind
    {
        /// <summary>No cookie.</summary>
        None = 0,

        /// <summary>The cookie of the last sign-in.</summary>
        Session = 1,

        /// <summary>A made-up cookie.</summary>
        Fake = 2,
    }

    /// <summary>Verifies any request sequence never fails the server, always sends the security headers, and never opens owner pages or reviews to the wrong caller.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WebApp_AnyRequests_StaySafe(CancellationToken cancellationToken)
    {
        var request = Gen.Select(
            FuzzHttp.Method,
            FuzzHttp.Path,
            FuzzHttp.Port,
            FuzzHttp.Host,
            FuzzHttp.Origin,
            Gen.Enum<BodyKind>(),
            Gen.Enum<CookieKind>(),
            FuzzInputs.Text,
            static (method, path, port, host, origin, body, cookie, text) => new Step(StepKind.Request, method, path, port, host, origin, body, cookie, text));
        var realistic = Gen.Select(
            Gen.OneOf(Routes),
            Gen.OneOf(WebAppHarness.OwnerPort, WebAppHarness.GuestPort),
            Gen.Enum<BodyKind>(),
            Gen.Enum<CookieKind>(),
            FuzzInputs.Text,
            static (route, port, body, cookie, text) => new Step(StepKind.Request, route.Method, route.Path, port, string.Empty, OriginFor(port), body, cookie, text));
        var step = Gen.Frequency(
            (RequestWeight, realistic),
            (RequestWeight, request),
            (1, Gen.Select(Gen.Enum<StepKind>(), FuzzInputs.Text, static (kind, text) => new Step(kind, "GET", "/", 0, string.Empty, string.Empty, BodyKind.None, CookieKind.None, text))));

        // The step seed 5C6BN_R06871 found, whatever the seed: a Host header whose international name does not decode once
        // left the in-process server waiting forever.
        await RunBoundedAsync(
            [new(StepKind.Request, "HEAD", "/%61dmin", WebAppHarness.GuestPort, "日本--podman--restricted", "http://127.0.0.1:9999", BodyKind.Garbage, CookieKind.None, "garbage")],
            cancellationToken);
        await step.Array[1, MaxSteps].SampleAsync(
            async sequence => await RunBoundedAsync(sequence, cancellationToken),
            iter: Sequences,
            threads: 1);
    }

    /// <summary>Gets the Origin a browser sends for a page served on a listener.</summary>
    /// <param name="port">Listener port.</param>
    /// <returns>The origin.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string OriginFor(int port) => port == WebAppHarness.OwnerPort ? "http://127.0.0.1:5180" : "https://demo.trycloudflare.com";

    /// <summary>Runs one sequence, failing with the step it stopped on when it takes too long.</summary>
    /// <param name="sequence">Steps to run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when the sequence does not finish in time.</exception>
    private static async Task RunBoundedAsync(Step[] sequence, CancellationToken cancellationToken)
    {
        // A request that never answers would otherwise hold every test that shares the harness until the whole run times out.
        var state = new SequenceState();
        try
        {
            await RunSequenceAsync(sequence, state, cancellationToken).WaitAsync(SequenceLimit, cancellationToken);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidDataException($"The sequence stopped on {state.Current} for {SequenceLimit}", ex);
        }
    }

    /// <summary>Runs one sequence against a freshly started app.</summary>
    /// <param name="sequence">Steps to run.</param>
    /// <param name="state">Tokens and cookies, and the step running now.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunSequenceAsync(Step[] sequence, SequenceState state, CancellationToken cancellationToken)
    {
        state.Current = "starting the app";
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);
        foreach (var step in sequence)
        {
            state.Current = step.ToString();
            switch (step.Kind)
            {
                case StepKind.SignIn:
                {
                    var (_, token) = harness.InviteGate.MintInvite(step.Text, lifetime: null);
                    state.Token = token;
                    var redeemed = await harness.RedeemAsync(token, cancellationToken);
                    state.Cookie = ReadSessionCookie(redeemed) ?? state.Cookie;
                    break;
                }

                case StepKind.RevokeAll:
                {
                    harness.InviteGate.RevokeAll();
                    state.Cookie = null;
                    break;
                }

                default:
                {
                    var context = await harness.SendAsync(step.Port, step.Method, "/", request => Configure(request, step, state), cancellationToken);
                    Check(step, state, context);
                    break;
                }
            }
        }

        state.Current = "the final sign-in check";
        await CheckFreshSessionAsync(harness, cancellationToken);
        state.Current = "stopping the app";
    }

    /// <summary>
    /// Checks, whatever the sequence did, that a collaborator who signs in now is refused every owner page, and that
    /// signing out ends the session.
    /// </summary>
    /// <param name="harness">Running app.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    /// <exception cref="InvalidDataException">Thrown when a collaborator reaches an owner page or stays signed in.</exception>
    private static async Task CheckFreshSessionAsync(WebAppHarness harness, CancellationToken cancellationToken)
    {
        var (_, token) = harness.InviteGate.MintInvite("final", lifetime: null);
        if (ReadSessionCookie(await harness.RedeemAsync(token, cancellationToken)) is not { } cookie)
        {
            // The sequence used up the sign-in rate limit, which refuses this sign-in as it should.
            return;
        }

        foreach (var path in OwnerOnlyPaths)
        {
            var context = await SendAsGuestAsync(harness, "GET", path, cookie, cancellationToken);
            if (context.Response.StatusCode != StatusCodes.Status403Forbidden)
            {
                throw new InvalidDataException($"A signed-in collaborator asked for {path} and got {context.Response.StatusCode}");
            }
        }

        _ = await SendAsGuestAsync(harness, "POST", "/auth/logout", cookie, cancellationToken);
        var after = await SendAsGuestAsync(harness, "GET", "/", cookie, cancellationToken);
        if (after.Response.StatusCode is >= StatusCodes.Status200OK and < StatusCodes.Status300MultipleChoices)
        {
            throw new InvalidDataException($"The session still works after signing out: {after.Response.StatusCode}");
        }
    }

    /// <summary>Sends a request from a collaborator's browser on the shared listener.</summary>
    /// <param name="harness">Running app.</param>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Path.</param>
    /// <param name="cookie">Session cookie value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The finished request.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task<HttpContext> SendAsGuestAsync(WebAppHarness harness, string method, string path, string cookie, CancellationToken cancellationToken) =>
        harness.SendAsync(
            WebAppHarness.GuestPort,
            method,
            "/",
            request =>
            {
                request.Path = path;
                request.Headers.Origin = OriginFor(WebAppHarness.GuestPort);
                request.Headers.Cookie = $"{RequestAccessHelpers.SessionCookieName}={cookie}";
            },
            cancellationToken);

    /// <summary>Fills in the request's headers, cookie and body.</summary>
    /// <param name="request">Request to fill in.</param>
    /// <param name="step">Generated step.</param>
    /// <param name="state">Tokens and cookies so far.</param>
    private static void Configure(HttpRequest request, Step step, SequenceState state)
    {
        // The path is escaped here, as a client must, because the harness reads its path argument as already escaped.
        request.Path = FuzzHttp.ToPath(step.Path);
        request.Host = FuzzHttp.ToHost(step.Host.Length == 0 ? request.Host.Value ?? string.Empty : step.Host);
        if (step.Origin.Length > 0)
        {
            request.Headers.Origin = step.Origin;
        }

        var cookie = step.Cookie switch
        {
            CookieKind.Session => state.Cookie,
            CookieKind.Fake => $"prs_{Uri.EscapeDataString(FuzzHttp.WellFormed(step.Text))}",
            _ => null,
        };
        if (cookie is not null)
        {
            request.Headers.Cookie = $"{RequestAccessHelpers.SessionCookieName}={cookie}";
        }

        var (contentType, body) = BuildBody(step, state);
        if (contentType is null)
        {
            return;
        }

        RequestBodies.Set(request, contentType, body);
    }

    /// <summary>Builds the request body for a step.</summary>
    /// <param name="step">Generated step.</param>
    /// <param name="state">Tokens and cookies so far.</param>
    /// <returns>The content type, or <see langword="null"/> for no body, and the body text.</returns>
    private static (string? ContentType, string Body) BuildBody(Step step, SequenceState state)
    {
        const string Form = "application/x-www-form-urlencoded";
        const string Json = "application/json";
        var text = FuzzHttp.WellFormed(step.Text);
        return step.Body switch
        {
            BodyKind.MintedToken => (Form, $"token={Uri.EscapeDataString(state.Token ?? text)}"),
            BodyKind.AnyToken => (Form, $"token={Uri.EscapeDataString(text)}"),
            BodyKind.AllowedReview => (Json, Target("reactiveui", "ReactiveUI", text.Length % MaxPullNumber)),
            BodyKind.AnyReview => (Json, Target(text, text, text.Length - 1)),
            BodyKind.Garbage => (Json, text),
            _ => (null, string.Empty),
        };
    }

    /// <summary>Builds a review request body.</summary>
    /// <param name="ownerName">Repository owner.</param>
    /// <param name="repositoryName">Repository name.</param>
    /// <param name="number">Pull request number.</param>
    /// <returns>The JSON text.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Target(string ownerName, string repositoryName, int number) =>
        new JsonObject { ["owner"] = ownerName, ["repository"] = repositoryName, ["pullNumber"] = number }.ToJsonString();

    /// <summary>Reads the session cookie a sign-in set.</summary>
    /// <param name="context">Completed sign-in request.</param>
    /// <returns>The cookie value, or <see langword="null"/> when none was set.</returns>
    private static string? ReadSessionCookie(HttpContext context)
    {
        var prefix = $"{RequestAccessHelpers.SessionCookieName}=";
        foreach (var header in context.Response.Headers.SetCookie)
        {
            if (header is null || !header.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var end = header.IndexOf(';', StringComparison.Ordinal);
            return header[prefix.Length..(end < 0 ? header.Length : end)];
        }

        return null;
    }

    /// <summary>Checks the safety rules for one response.</summary>
    /// <param name="step">Generated step.</param>
    /// <param name="state">Tokens and cookies so far.</param>
    /// <param name="context">Completed request.</param>
    /// <exception cref="InvalidDataException">Thrown when a rule does not hold.</exception>
    private static void Check(Step step, SequenceState state, HttpContext context)
    {
        var status = context.Response.StatusCode;
        var describe = $"{step.Method} {step.Path} on {step.Port} gave {status}";
        if (status >= FirstServerError)
        {
            throw new InvalidDataException($"Server error: {describe}");
        }

        if (context.Response.Headers.XFrameOptions != "DENY" || string.IsNullOrEmpty(context.Response.Headers.ContentSecurityPolicy))
        {
            throw new InvalidDataException($"Security headers missing: {describe}");
        }

        CheckAccess(step, state, context, describe);
    }

    /// <summary>Checks a successful response went only to a caller allowed to have it.</summary>
    /// <param name="step">Generated step.</param>
    /// <param name="state">Tokens and cookies so far.</param>
    /// <param name="context">Completed request.</param>
    /// <param name="describe">Request description for failure messages.</param>
    /// <exception cref="InvalidDataException">Thrown when the wrong caller got a successful response.</exception>
    private static void CheckAccess(Step step, SequenceState state, HttpContext context, string describe)
    {
        if (context.Response.StatusCode is < StatusCodes.Status200OK or >= StatusCodes.Status300MultipleChoices)
        {
            return;
        }

        var path = context.Request.Path.Value ?? string.Empty;
        if (step.Port != WebAppHarness.OwnerPort && Array.Exists(OwnerOnlyPaths, p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"Owner page served off the owner listener: {describe}");
        }

        var signedIn = step.Cookie == CookieKind.Session && state.Cookie is not null;
        if (path == "/api/reviews" && step.Port == WebAppHarness.GuestPort && !signedIn)
        {
            throw new InvalidDataException($"Review accepted without a session: {describe}");
        }
    }

    /// <summary>Tokens and cookies collected during a sequence.</summary>
    [DebuggerDisplay("Signed in = {Cookie is not null}")]
    private sealed class SequenceState
    {
        /// <summary>Gets or sets the last minted invite token.</summary>
        public string? Token { get; set; }

        /// <summary>Gets or sets the last session cookie.</summary>
        public string? Cookie { get; set; }

        /// <summary>Gets or sets what the sequence is doing now.</summary>
        public string Current { get; set; } = string.Empty;
    }

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Method">HTTP method.</param>
    /// <param name="Path">Request path.</param>
    /// <param name="Port">Local port the request arrives on.</param>
    /// <param name="Host">Host header, or empty to keep the harness default.</param>
    /// <param name="Origin">Origin header, or empty for none.</param>
    /// <param name="Body">How the body is built.</param>
    /// <param name="Cookie">Which session cookie is sent.</param>
    /// <param name="Text">Free text for labels, tokens and bodies.</param>
    [DebuggerDisplay("{Kind} {Method} {Path} {Port}")]
    private sealed record Step(StepKind Kind, string Method, string Path, int Port, string Host, string Origin, BodyKind Body, CookieKind Cookie, string Text);
}
