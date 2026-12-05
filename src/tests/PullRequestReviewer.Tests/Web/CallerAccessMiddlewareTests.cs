// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="CallerAccessMiddleware"/> and the sign-in endpoints, run through the real pipeline.</summary>
[DebuggerDisplay("CallerAccessMiddlewareTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class CallerAccessMiddlewareTests
{
    /// <summary>JSON body of a review request.</summary>
    private const string ReviewRequestJson = """{"owner":"reactiveui","repository":"ReactiveUI","pullNumber":12}""";

    /// <summary>Owner-only status endpoint.</summary>
    private const string AdminStatusPath = "/api/admin/status";

    /// <summary>Review request endpoint.</summary>
    private const string ReviewsPath = "/api/reviews";

    /// <summary>A local port the app does not listen on.</summary>
    private const int UnknownPort = 9999;

    /// <summary>Verifies the owner port with a loopback host reaches the owner-only status endpoint.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OwnerPort_LoopbackHost_ReachesAdminStatus(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(WebAppHarness.OwnerPort, "GET", AdminStatusPath, configure: null, cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status200OK);
    }

    /// <summary>Verifies a web page using DNS rebinding (a foreign Host on the owner port) is refused and audited.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OwnerPort_ForeignHost_IsRejected(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(
            WebAppHarness.OwnerPort,
            "GET",
            AdminStatusPath,
            static request => request.Host = new("rebind.evil.example", WebAppHarness.OwnerPort),
            cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status400BadRequest);
        await Assert.That(harness.AuditEntries.Exists(static e => e.Action == "host.rejected")).IsTrue();
    }

    /// <summary>Verifies another web site cannot drive the owner page through the owner's browser.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OwnerPort_CrossSiteOrigin_IsRejected(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(
            WebAppHarness.OwnerPort,
            "POST",
            ReviewsPath,
            static request =>
            {
                request.Headers.Origin = "https://evil.example";
                SetJsonBody(request, ReviewRequestJson);
            },
            cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
        await Assert.That(harness.Cli.AgentSpec).IsNull();
    }

    /// <summary>Verifies a request on any other local port is refused.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UnknownPort_IsRejected(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(UnknownPort, "GET", "/", configure: null, cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status404NotFound);
    }

    /// <summary>Verifies the guest port never trusts a loopback Host or proxy headers: without a session it is anonymous.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GuestPort_LoopbackHostWithoutSession_IsAnonymous(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(
            WebAppHarness.GuestPort,
            "GET",
            AdminStatusPath,
            static request => request.Host = new("127.0.0.1", WebAppHarness.OwnerPort),
            cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status401Unauthorized);
    }

    /// <summary>Verifies a signed-out visitor gets the sign-in page with strict security headers.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GuestPort_WithoutSession_GetsSignInPageWithSecurityHeaders(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(WebAppHarness.GuestPort, "GET", "/", configure: null, cancellationToken);
        var html = await ReadBodyAsync(response, cancellationToken);
        var headers = response.Response.Headers;

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status401Unauthorized);
        await Assert.That(html).Contains("invite-form");
        await Assert.That(headers.ContentSecurityPolicy.ToString()).Contains("frame-ancestors 'none'");
        await Assert.That(headers.ContentSecurityPolicy.ToString()).DoesNotContain("unsafe-inline");
        await Assert.That(headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
        await Assert.That(headers["Referrer-Policy"].ToString()).IsEqualTo("no-referrer");
    }

    /// <summary>Verifies a collaborator session can request reviews, is limited to one at a time, never reaches Admin, and ends when the invite is revoked.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GuestPort_RedeemedSession_ReviewsButNeverAdmin(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Cli.AgentGate = gate.Task;
        var (record, token) = harness.InviteGate.MintInvite("reviewer-1", lifetime: null);

        var redeemed = await harness.RedeemAsync(token, cancellationToken);
        var setCookie = redeemed.Response.Headers.SetCookie.ToString();
        var cookie = setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];

        await Assert.That(redeemed.Response.StatusCode).IsEqualTo(StatusCodes.Status302Found);
        await Assert.That(setCookie).StartsWith(RequestAccessHelpers.SessionCookieName);
        await Assert.That(setCookie.ToLowerInvariant()).Contains("secure");
        await Assert.That(setCookie.ToLowerInvariant()).Contains("httponly");
        await Assert.That(setCookie.ToLowerInvariant()).Contains("samesite=strict");

        var admin = await SendWithCookieAsync(harness, "GET", AdminStatusPath, cookie, body: null, cancellationToken);
        var adminPage = await SendWithCookieAsync(harness, "GET", "/admin", cookie, body: null, cancellationToken);
        var review = await SendWithCookieAsync(harness, "POST", ReviewsPath, cookie, ReviewRequestJson, cancellationToken);
        var secondReview = await SendWithCookieAsync(harness, "POST", ReviewsPath, cookie, ReviewRequestJson, cancellationToken);

        await Assert.That(admin.Response.StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
        await Assert.That(adminPage.Response.StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
        await Assert.That(review.Response.StatusCode).IsEqualTo(StatusCodes.Status202Accepted);
        await Assert.That(secondReview.Response.StatusCode).IsEqualTo(StatusCodes.Status429TooManyRequests);

        _ = harness.InviteGate.RevokeInvite(record.Id);
        gate.SetResult();
        var afterRevoke = await SendWithCookieAsync(harness, "POST", ReviewsPath, cookie, ReviewRequestJson, cancellationToken);

        await Assert.That(afterRevoke.Response.StatusCode).IsEqualTo(StatusCodes.Status401Unauthorized);
        await Assert.That(harness.AuditEntries.Exists(static e => e.Action == "invite.redeem" && e.Outcome == AuditOutcomes.Success)).IsTrue();
        await Assert.That(harness.AuditEntries.Exists(static e => e.Action == "session.rejected")).IsTrue();
    }

    /// <summary>Verifies a wrong token is refused and audited without issuing a cookie.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Redeem_WrongToken_RedirectsWithErrorAndAudits(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.RedeemAsync("prr_not-a-real-token", cancellationToken);

        await Assert.That(response.Response.Headers.Location.ToString()).IsEqualTo("/?inviteError=1");
        await Assert.That(response.Response.Headers.SetCookie.Count).IsEqualTo(0);
        await Assert.That(harness.AuditEntries.Exists(static e => e.Action == "invite.redeem" && e.Outcome == AuditOutcomes.Denied)).IsTrue();
    }

    /// <summary>Verifies the invite landing page never needs the token in its URL path.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvitePage_IsServedWithoutToken(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);

        var response = await harness.SendAsync(WebAppHarness.GuestPort, "GET", "/invite", configure: null, cancellationToken);
        var html = await ReadBodyAsync(response, cancellationToken);

        await Assert.That(response.Response.StatusCode).IsEqualTo(StatusCodes.Status200OK);
        await Assert.That(html).Contains("/invite.js");
    }

    /// <summary>Verifies signing out ends the session on the server, so a copied cookie stops working.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Logout_EndsServerSession(CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);
        var (_, token) = harness.InviteGate.MintInvite("reviewer-2", lifetime: null);
        var redeemed = await harness.RedeemAsync(token, cancellationToken);
        var setCookie = redeemed.Response.Headers.SetCookie.ToString();
        var cookie = setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];

        _ = await SendWithCookieAsync(harness, "POST", "/auth/logout", cookie, body: null, cancellationToken);
        var after = await SendWithCookieAsync(harness, "GET", "/", cookie, body: null, cancellationToken);

        await Assert.That(after.Response.StatusCode).IsEqualTo(StatusCodes.Status401Unauthorized);
    }

    /// <summary>Sends a guest-port request carrying <paramref name="cookie"/>.</summary>
    /// <param name="harness">Harness.</param>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Path.</param>
    /// <param name="cookie">Cookie pair.</param>
    /// <param name="body">Optional JSON body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The completed context.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<HttpContext> SendWithCookieAsync(
        WebAppHarness harness,
        string method,
        string path,
        string cookie,
        string? body,
        CancellationToken cancellationToken) =>
        harness.SendAsync(
            WebAppHarness.GuestPort,
            method,
            path,
            request =>
            {
                request.Headers.Cookie = cookie;
                request.Headers.Origin = "https://demo.trycloudflare.com";
                if (body is not null)
                {
                    SetJsonBody(request, body);
                }
            },
            cancellationToken);

    /// <summary>Sets a JSON request body, and a body pipe over it so JSON binding (which reads the pipe) sees it.</summary>
    /// <param name="request">Request.</param>
    /// <param name="json">JSON text.</param>
    private static void SetJsonBody(HttpRequest request, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        request.ContentType = "application/json";
        request.ContentLength = bytes.Length;
        request.Body = new MemoryStream(bytes);
        request.HttpContext.Features.Set<IRequestBodyPipeFeature>(new RequestBodyPipeFeature(request.HttpContext));
        request.HttpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
    }

    /// <summary>Reads the response body as text.</summary>
    /// <param name="context">Completed context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Body text.</returns>
    private static async Task<string> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    /// <summary>Tells Minimal API binding that the hand-built request carries a body.</summary>
    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        /// <inheritdoc />
        public bool CanHaveBody => true;
    }
}
