// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.AspNetCore.Http.HttpResults;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Endpoints;

/// <summary>Maps invite sign-in, sign-out, review dispatch, and owner status HTTP endpoints.</summary>
public static class WebEndpoints
{
    /// <summary>Audit category for sign-in events.</summary>
    private const string AuthCategory = "auth";

    /// <summary>Gets the name of the rate limiting policy applied to invite redemption.</summary>
    public static string RedeemRateLimitPolicy => "redeem";

    /// <summary>Registers Minimal API endpoints on <paramref name="app"/>.</summary>
    /// <param name="app">Endpoint route builder.</param>
    public static void MapReviewerEndpoints(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        _ = app.MapGet("/healthz", static () => TypedResults.Text("ok"));
        _ = app.MapGet("/invite", static () => TypedResults.Content(SignInPage.Render(showError: false), "text/html; charset=utf-8"));
        _ = app.MapPost("/auth/redeem", RedeemInviteFormAsync).RequireRateLimiting(RedeemRateLimitPolicy).DisableAntiforgery();
        _ = app.MapPost("/auth/logout", LogoutGuest).DisableAntiforgery();
        _ = app.MapPost("/api/reviews", TriggerReview);
        _ = app.MapGet("/api/admin/status", GetAdminStatus);
    }

    /// <summary>Exchanges an invite token posted from the sign-in page for a session cookie.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="ports">Listener ports.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <returns>Redirect result.</returns>
    internal static async Task<RedirectHttpResult> RedeemInviteFormAsync(
        HttpContext context,
        InviteGate inviteGate,
        ListenerPorts ports,
        SecurityAuditLog auditLog,
        TimeProvider timeProvider)
    {
        // The owner never needs an invite, and cookies issued on the owner port would be useless to a collaborator.
        if (!RequestAccessHelpers.IsGuestListener(context, ports) || !context.Request.HasFormContentType)
        {
            return TypedResults.Redirect("/");
        }

        var token = await ReadTokenAsync(context).ConfigureAwait(false);
        var source = RequestAccessHelpers.DescribeSource(context, ports);
        if (token is null || !inviteGate.TryRedeemInvite(token, out var sessionToken, out var label))
        {
            _ = auditLog.Record(AuthCategory, "invite.redeem", AuditOutcomes.Denied, "anonymous", source, target: null, "Invite token unknown, expired or revoked.");
            return TypedResults.Redirect("/?inviteError=1");
        }

        _ = auditLog.Record(AuthCategory, "invite.redeem", AuditOutcomes.Success, label, source, target: null, "Session cookie issued.");
        RequestAccessHelpers.IssueSessionCookie(context, sessionToken, timeProvider.GetUtcNow());
        return TypedResults.Redirect("/");
    }

    /// <summary>Ends the collaborator's session on the server, clears the cookie and returns to the sign-in page.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="ports">Listener ports.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>Redirect result.</returns>
    internal static RedirectHttpResult LogoutGuest(HttpContext context, InviteGate inviteGate, ListenerPorts ports, SecurityAuditLog auditLog)
    {
        if (context.Request.Cookies.TryGetValue(RequestAccessHelpers.SessionCookieName, out var sessionToken)
            && inviteGate.EndSession(sessionToken))
        {
            var label = context.User.Identity?.Name ?? "collaborator";
            _ = auditLog.Record(AuthCategory, "session.signout", AuditOutcomes.Success, label, RequestAccessHelpers.DescribeSource(context, ports), target: null, detail: null);
        }

        RequestAccessHelpers.ClearSessionCookie(context);
        return TypedResults.Redirect("/");
    }

    /// <summary>Dispatches a pull request review for the signed-in caller.</summary>
    /// <param name="target">Pull request target.</param>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <returns>HTTP 202, or an error status.</returns>
    internal static Results<JsonHttpResult<ReviewTriggerResponse>, UnauthorizedHttpResult, ProblemHttpResult> TriggerReview(
        PullRequestTarget target,
        HttpContext context,
        PullRequestReviewDispatcher dispatcher)
    {
        if (RequestAccessHelpers.ToRequester(context.User) is not { } requester)
        {
            return TypedResults.Unauthorized();
        }

        try
        {
            var run = dispatcher.Dispatch(target, requester);
            var payload = new ReviewTriggerResponse(run.Id, run.Target, run.AgentKind, run.TriggeredBy);
            return TypedResults.Json(payload, WebJsonContext.Default.ReviewTriggerResponse, statusCode: StatusCodes.Status202Accepted);
        }
        catch (ReviewLimitException ex)
        {
            return TypedResults.Problem(detail: ex.Message, statusCode: StatusCodes.Status429TooManyRequests);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Returns status to the owner only.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <returns>JSON status response or 403.</returns>
    internal static Results<JsonHttpResult<AdminStatusResponse>, StatusCodeHttpResult> GetAdminStatus(
        HttpContext context,
        InviteGate inviteGate,
        ReviewerSettingsStore settingsStore,
        TunnelHost tunnelHost)
    {
        if (RequestAccessHelpers.ToRequester(context.User) is not { IsOwner: true })
        {
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        }

        var current = settingsStore.Current;
        var payload = new AdminStatusResponse(
            current.AllowedOwners,
            current.Agent.Kind,
            tunnelHost.Current,
            inviteGate.CurrentInvites.Count);
        return TypedResults.Json(payload, WebJsonContext.Default.AdminStatusResponse);
    }

    /// <summary>Reads the invite token from the sign-in form.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>The token, or <see langword="null"/> when the form cannot be read.</returns>
    private static async Task<string?> ReadTokenAsync(HttpContext context)
    {
        try
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
            return form["token"].ToString();
        }
        catch (InvalidDataException)
        {
            // The form reader refuses values such as %00 that decode to characters no token holds.
            return null;
        }
    }
}
