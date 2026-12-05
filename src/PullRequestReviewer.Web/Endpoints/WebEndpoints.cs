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

/// <summary>Maps invite redemption, session sign-out, review dispatch, and owner status HTTP endpoints.</summary>
public static class WebEndpoints
{
    /// <summary>Registers Minimal API endpoints on <paramref name="app"/>.</summary>
    /// <param name="app">Endpoint route builder.</param>
    public static void MapReviewerEndpoints(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        _ = app.MapGet("/healthz", static () => TypedResults.Ok("ok"));
        _ = app.MapGet("/invite/{token}", RedeemInviteLink);
        _ = app.MapPost("/auth/redeem", RedeemInviteFormAsync);
        _ = app.MapPost("/auth/logout", LogoutGuest);
        _ = app.MapPost("/api/reviews", TriggerReview);
        _ = app.MapGet("/api/admin/status", GetAdminStatus);
    }

    /// <summary>Redeems a single-use invite token from a <c>/invite/{token}</c> URL and sets the session cookie.</summary>
    /// <param name="token">Raw invite token.</param>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <returns>Redirect result.</returns>
    internal static RedirectHttpResult RedeemInviteLink(
        string token,
        HttpContext context,
        InviteGate inviteGate,
        TimeProvider timeProvider)
    {
        if (!inviteGate.TryRedeemInvite(token, out var sessionToken, out _))
        {
            return TypedResults.Redirect("/?inviteError=1");
        }

        RequestAccessHelpers.IssueSessionCookie(context, sessionToken, timeProvider.GetUtcNow());
        return TypedResults.Redirect("/");
    }

    /// <summary>Redeems a single-use invite token submitted from the HTML invite form.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <returns>Redirect result.</returns>
    internal static async Task<RedirectHttpResult> RedeemInviteFormAsync(
        HttpContext context,
        InviteGate inviteGate,
        TimeProvider timeProvider)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
        var token = form["token"].ToString();
        if (!inviteGate.TryRedeemInvite(token, out var sessionToken, out _))
        {
            return TypedResults.Redirect("/?inviteError=1");
        }

        RequestAccessHelpers.IssueSessionCookie(context, sessionToken, timeProvider.GetUtcNow());
        return TypedResults.Redirect("/");
    }

    /// <summary>Clears the guest session cookie and redirects to the root page.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <returns>Redirect result.</returns>
    internal static RedirectHttpResult LogoutGuest(HttpContext context)
    {
        context.Response.Cookies.Delete(RequestAccessHelpers.SessionCookieName, new CookieOptions { Path = "/" });
        return TypedResults.Redirect("/");
    }

    /// <summary>Dispatches an on-demand pull request review for an authenticated caller.</summary>
    /// <param name="target">Pull request target.</param>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <returns>HTTP 202 response or typed error status.</returns>
    internal static Results<JsonHttpResult<ReviewTriggerResponse>, UnauthorizedHttpResult, ProblemHttpResult> TriggerReview(
        PullRequestTarget target,
        HttpContext context,
        InviteGate inviteGate,
        PullRequestReviewDispatcher dispatcher)
    {
        var caller = RequestAccessHelpers.ResolveCaller(context, inviteGate);
        if (!caller.IsAuthenticated)
        {
            return TypedResults.Unauthorized();
        }

        try
        {
            var run = dispatcher.Dispatch(target, caller.Label);
            var payload = new ReviewTriggerResponse(run.Id, run.Target, run.AgentKind, run.TriggeredBy);
            return TypedResults.Json(payload, WebJsonContext.Default.ReviewTriggerResponse, statusCode: StatusCodes.Status202Accepted);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return TypedResults.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Returns administrative status to direct localhost callers only.</summary>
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
        var caller = RequestAccessHelpers.ResolveCaller(context, inviteGate);
        if (!caller.IsLocalOwner)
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
}
