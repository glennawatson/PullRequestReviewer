// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Endpoints;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="WebEndpoints"/> called directly.</summary>
[DebuggerDisplay("WebEndpointsTests")]
public sealed class WebEndpointsTests : IDisposable
{
    /// <summary>Owner listener port.</summary>
    private const int OwnerPort = 5180;

    /// <summary>Collaborator listener port.</summary>
    private const int GuestPort = 5181;

    /// <summary>Home page.</summary>
    private const string Home = "/";

    /// <summary>Settings file for the test.</summary>
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"prr-endpoints-{Guid.NewGuid():N}.json");

    /// <summary>Invite gate.</summary>
    private readonly InviteGate _inviteGate = new(TimeProvider.System);

    /// <summary>Audit log.</summary>
    private readonly SecurityAuditLog _auditLog = new(TimeProvider.System);

    /// <summary>Gets the listener ports.</summary>
    private static ListenerPorts Ports => new(OwnerPort, GuestPort);

    /// <summary>Gets a signed-in collaborator.</summary>
    private static ClaimsPrincipal Guest => RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, "alice", "inv-1", "hash"));

    /// <inheritdoc />
    public void Dispose()
    {
        _inviteGate.Dispose();
        _auditLog.Dispose();
        File.Delete(_settingsPath);
    }

    /// <summary>Verifies the owner port and requests without a form never redeem an invite.</summary>
    /// <param name="port">Port the request arrived on.</param>
    /// <param name="withForm">Whether the request carries a form.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerPort, true)]
    [Arguments(GuestPort, false)]
    public async Task RedeemInviteForm_NotGuestForm_RedirectsHome(int port, bool withForm)
    {
        var context = CreateContext(port);
        if (withForm)
        {
            context.Request.ContentType = "application/x-www-form-urlencoded";
        }

        var result = await WebEndpoints.RedeemInviteFormAsync(context, _inviteGate, Ports, _auditLog, TimeProvider.System);

        await Assert.That(result.Url).IsEqualTo(Home);
        await Assert.That(context.Response.Headers.SetCookie.Count).IsEqualTo(0);
    }

    /// <summary>Verifies sign-out ends a live session and names the user, or "collaborator" when the page has no name.</summary>
    /// <param name="name">Signed-in name, or empty for none.</param>
    /// <param name="withIdentity">Whether the user has an identity at all.</param>
    /// <param name="expectedActor">Expected audit actor.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("alice", true, "alice")]
    [Arguments("", true, "collaborator")]
    [Arguments("", false, "collaborator")]
    public async Task LogoutGuest_EndsSessionAndAudits(string name, bool withIdentity, string expectedActor)
    {
        var entries = new List<AuditEntry>();
        using var subscription = _auditLog.Entries.Subscribe(entries.Add);
        var (_, secret) = _inviteGate.MintInvite("alice", lifetime: null);
        _ = _inviteGate.TryRedeemInvite(secret, out var sessionToken, out _);
        var context = CreateContext(GuestPort);
        context.Request.Headers.Cookie = $"{RequestAccessHelpers.SessionCookieName}={sessionToken}";
        context.User = withIdentity
            ? new(new ClaimsIdentity(name.Length > 0 ? [new Claim(ClaimTypes.Name, name)] : [], "test"))
            : new();

        var result = WebEndpoints.LogoutGuest(context, _inviteGate, Ports, _auditLog);

        await Assert.That(result.Url).IsEqualTo(Home);
        await Assert.That(entries[^1].Actor).IsEqualTo(expectedActor);
        await Assert.That(_inviteGate.TryValidateSession(sessionToken, out _)).IsFalse();
    }

    /// <summary>Verifies a signed-out caller, a repository outside the allow list and an invalid target each get the right error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TriggerReview_MapsErrors()
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default with { AllowedOwners = ["reactiveui"] }, _settingsPath);
        using var dispatcher = new PullRequestReviewDispatcher(store, new FakeProcessRunner());
        var signedIn = CreateContext(GuestPort);
        signedIn.User = Guest;

        var signedOut = WebEndpoints.TriggerReview(new("reactiveui", "ReactiveUI", 1), CreateContext(GuestPort), dispatcher);
        var notAllowed = WebEndpoints.TriggerReview(new("someone", "else", 1), signedIn, dispatcher);
        var invalid = WebEndpoints.TriggerReview(new("bad owner!", "repo", 1), signedIn, dispatcher);

        await Assert.That(signedOut.Result).IsTypeOf<UnauthorizedHttpResult>();
        await Assert.That(((ProblemHttpResult)notAllowed.Result).StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
        await Assert.That(((ProblemHttpResult)invalid.Result).StatusCode).IsEqualTo(StatusCodes.Status400BadRequest);
    }

    /// <summary>Verifies a collaborator cannot read the owner status.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetAdminStatus_Guest_IsForbidden()
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        await using var tunnelHost = new TunnelHost(store, new FakeProcessRunner());
        var context = CreateContext(GuestPort);
        context.User = Guest;

        var result = WebEndpoints.GetAdminStatus(context, _inviteGate, store, tunnelHost);

        await Assert.That(((StatusCodeHttpResult)result.Result).StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
    }

    /// <summary>Verifies a request with no path is treated as the home page and the owner passes through.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CallerAccessMiddleware_NoPath_TreatedAsHome()
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, _settingsPath);
        await using var tunnelHost = new TunnelHost(store, new FakeProcessRunner());
        var reached = false;
        var middleware = new CallerAccessMiddleware(
            _ =>
            {
                reached = true;
                return Task.CompletedTask;
            },
            _inviteGate,
            Ports,
            tunnelHost,
            store,
            _auditLog);
        var context = CreateContext(OwnerPort);
        context.Request.Path = default;

        await middleware.InvokeAsync(context);

        await Assert.That(reached).IsTrue();
        await Assert.That(RequestAccessHelpers.ToRequester(context.User)!.IsOwner).IsTrue();
    }

    /// <summary>Verifies a sign-in form whose token decodes to a null character is refused like any unknown token, not with a server error. The fuzz tests found it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RedeemInviteForm_TokenWithNullCharacter_IsRefused()
    {
        var entries = new List<AuditEntry>();
        using var subscription = _auditLog.Entries.Subscribe(entries.Add);
        var context = CreateContext(GuestPort);
        context.Request.Method = "POST";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Body = new MemoryStream("token=prr_%00"u8.ToArray());

        var result = await WebEndpoints.RedeemInviteFormAsync(context, _inviteGate, Ports, _auditLog, TimeProvider.System);

        await Assert.That(result.Url).IsEqualTo("/?inviteError=1");
        await Assert.That(context.Response.Headers.SetCookie.Count).IsEqualTo(0);
        await Assert.That(entries[^1].Outcome).IsEqualTo(AuditOutcomes.Denied);
    }

    /// <summary>Creates a request context.</summary>
    /// <param name="port">Local port.</param>
    /// <returns>Context.</returns>
    private static DefaultHttpContext CreateContext(int port)
    {
        var context = new DefaultHttpContext();
        context.Connection.LocalPort = port;
        context.Request.Host = new("localhost");
        return context;
    }
}
