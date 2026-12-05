// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.HttpResults;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web;

/// <summary>Maps Minimal API authentication, repository typeahead, review execution, agentic discovery and owner admin routes.</summary>
internal static class ReviewerEndpoints
{
    /// <summary>Placeholder string replacing redacted secrets in Admin UI payloads.</summary>
    private const string RedactedSecretPlaceholder = "********";

    /// <summary>Audit actor name for unauthenticated callers.</summary>
    private const string AnonymousActor = "anonymous";

    /// <summary>Audit actor name for the direct local PC owner.</summary>
    private const string LocalOwnerActor = "local-owner";

    /// <summary>Default limit when repository search omits <c>limit</c>.</summary>
    private const int DefaultSearchLimit = 25;

    /// <summary>Maximum limit accepted on repository search.</summary>
    private const int MaxSearchLimit = 100;

    /// <summary>Endpoint catalog advertised by <c>/api/agent/manifest</c>.</summary>
    private static readonly AgentEndpointDescriptor[] AgentEndpoints =
    [
        new("GET", "/api/agent/manifest", "Returns caller scope, allowed GitHub owners and endpoint metadata.", null, nameof(ServiceDiscoveryDocument)),
        new("GET", "/api/repositories/search?q={query}&owner={owner}&limit=25", "Fast ranked lookup of allowed repositories.", null, "RepositoryEntry[]"),
        new("GET", "/api/repositories/{owner}/{repo}/pulls?q={filter}", "Lists open pull requests for an allowed repository.", null, "GitHubPullRequestSummary[]"),
        new("POST", "/api/reviews", "Enqueues an asynchronous AI pull request review job.", nameof(TriggerReviewRequest), nameof(ReviewJobSummary)),
        new("POST", "/api/agent/reviews/run", "Runs an AI pull request review to completion and returns verified metadata.", nameof(TriggerReviewRequest), nameof(ReviewJobSummary)),
        new("GET", "/api/reviews/{jobId}", "Reads the current summary, dependency list and verified output of a review job.", null, nameof(ReviewJobSummary)),
        new("GET", "/api/reviews/{jobId}/feed?afterIndex=0", "Polls incremental progress events and job state.", null, nameof(ReviewEventFeedSlice)),
        new("GET", "/api/reviews/{jobId}/events", "Streams real-time Server-Sent Events for a review job.", null, "text/event-stream"),
    ];

    /// <summary>Maps all application routes onto <paramref name="app"/>.</summary>
    /// <param name="app">The Minimal API web application.</param>
    internal static void MapReviewerEndpoints(WebApplication app)
    {
        MapAuthRoutes(app);
        MapAgentAndRepositoryRoutes(app);
        MapReviewRoutes(app);
        MapAdminRoutes(app);
    }

    /// <summary>Returns current authentication status and configured source metadata.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="oauthService">GitHub OAuth service.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <returns>JSON authentication status.</returns>
    internal static IResult HandleAuthStatus(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        ReviewerSettingsStore settingsStore,
        InviteTokenService inviteService,
        GitHubOAuthService oauthService,
        TunnelManager tunnelManager)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        var opts = settingsStore.CurrentOptions;
        var payload = new AuthStatusResponse(
            caller.Role,
            caller.Label,
            caller.ScopedRepository,
            caller.ExpiresAt,
            caller.IsDirectLocalConnection,
            inviteService.IsRemoteAccessEnabled,
            opts.GitHubOAuth.GuestMode,
            oauthService.IsConfigured,
            tunnelManager.Current.SupportsServerSentEvents,
            opts.AllowedOrganisations,
            opts.AllowedPersonalOwners);
        return TypedResults.Json(payload, WebApiJsonContext.Default.AuthStatusResponse);
    }

    /// <summary>Exchanges the local owner bootstrap token for an HttpOnly session cookie on direct loopback connections.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="body">Owner token payload.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>HTTP response result.</returns>
    internal static IResult HandleOwnerSessionExchange(
        HttpContext context,
        TokenExchangeRequest body,
        WebRequestAuthenticator authenticator,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog)
    {
        var probe = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (!probe.IsDirectLocalConnection)
        {
            return ForbiddenError("Owner authentication is restricted to direct non-tunneled local loopback connections.");
        }

        if (!inviteService.VerifyOwnerToken(body.Token))
        {
            auditLog.Record(AnonymousActor, "auth", "Rejected invalid owner bootstrap token attempt.");
            return TypedResults.Json(
                new("Invalid owner bootstrap token."),
                WebApiJsonContext.Default.ApiErrorResponse,
                statusCode: StatusCodes.Status401Unauthorized);
        }

        WebRequestAuthenticator.WriteSessionCookie(context, WebRequestAuthenticator.OwnerCookieName, body.Token.Trim(), expiresAt: null);
        auditLog.Record(LocalOwnerActor, "auth", "Established local owner admin session.");
        return TypedResults.NoContent();
    }

    /// <summary>Redeems a single-use guest invitation token via POST into an HttpOnly session cookie.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="body">Guest invite payload.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>HTTP response result.</returns>
    internal static IResult HandleRedeemGuestInvite(
        HttpContext context,
        TokenExchangeRequest body,
        ReviewerSettingsStore settingsStore,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog)
    {
        var opts = settingsStore.CurrentOptions;
        if (opts.GitHubOAuth.GuestMode == GuestAuthMode.GitHubOAuth)
        {
            return ForbiddenError("This host requires GitHub OAuth sign-in for guests.");
        }

        if (opts.GitHubOAuth.GuestMode == GuestAuthMode.InviteAndGitHubOAuth)
        {
            return ForbiddenError("Use the GitHub OAuth login flow alongside your invitation token.");
        }

        var sessionMinutes = Math.Max(1, opts.Tunnel.DefaultSessionExpiryMinutes);
        if (!inviteService.TryRedeemInviteForSession(body.Token, TimeSpan.FromMinutes(sessionMinutes), out var sessionSecret, out var principal))
        {
            auditLog.Record(AnonymousActor, "auth", "Rejected expired, revoked or invalid guest invitation redemption.");
            return TypedResults.Json(
                new("Invitation token is invalid, expired, exhausted, or remote sharing is closed."),
                WebApiJsonContext.Default.ApiErrorResponse,
                statusCode: StatusCodes.Status401Unauthorized);
        }

        WebRequestAuthenticator.WriteSessionCookie(context, WebRequestAuthenticator.GuestCookieName, sessionSecret, principal.ExpiresAt);
        auditLog.Record(principal.Label, "auth", $"Redeemed invitation {principal.OriginInviteId} into guest session.");
        return TypedResults.NoContent();
    }

    /// <summary>Clears browser session cookies.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <returns>No-content result.</returns>
    internal static IResult HandleLogout(HttpContext context)
    {
        WebRequestAuthenticator.ClearSessionCookies(context);
        return TypedResults.NoContent();
    }

    /// <summary>Redirects a guest to GitHub's PKCE OAuth authorization screen.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="invite">Optional paired invitation token.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="oauthService">GitHub OAuth service.</param>
    /// <returns>Redirect or error result.</returns>
    internal static IResult HandleGitHubOAuthLogin(
        HttpContext context,
        string? invite,
        InviteTokenService inviteService,
        GitHubOAuthService oauthService)
    {
        if (!inviteService.IsRemoteAccessEnabled)
        {
            return ForbiddenError("Remote guest access is currently closed by the host owner.");
        }

        if (!oauthService.IsConfigured)
        {
            return TypedResults.BadRequest(new ApiErrorResponse("GitHub OAuth is not configured on this host."));
        }

        var scheme = context.Request.IsHttps || string.Equals(context.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase)
            ? "https"
            : "http";
        var callbackUri = new Uri($"{scheme}://{context.Request.Host}/api/auth/github/callback");
        var redirectUrl = oauthService.CreateAuthorizationChallenge(callbackUri, invite);
        return TypedResults.Redirect(redirectUrl.ToString());
    }

    /// <summary>Handles GitHub's OAuth callback and issues a guest session cookie when allow-listed.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="code">GitHub OAuth code.</param>
    /// <param name="state">PKCE state token.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Redirect or error result.</returns>
    internal static async Task<IResult> HandleGitHubOAuthCallbackAsync(
        HttpContext context,
        string? code,
        string? state,
        CancellationToken cancellationToken)
    {
        var services = context.RequestServices;
        var inviteService = services.GetRequiredService<InviteTokenService>();
        var oauthService = services.GetRequiredService<GitHubOAuthService>();
        var settingsStore = services.GetRequiredService<ReviewerSettingsStore>();
        var auditLog = services.GetRequiredService<SecurityAuditLog>();

        if (!inviteService.IsRemoteAccessEnabled)
        {
            return ForbiddenError("Remote guest access is closed.");
        }

        var verified = await oauthService.CompleteCallbackAsync(code, state, cancellationToken).ConfigureAwait(false);
        if (verified is null)
        {
            auditLog.Record(AnonymousActor, "auth", "Rejected GitHub OAuth callback (unlisted user or invalid state).");
            return ForbiddenError("GitHub account is not on this host's guest allow-list.");
        }

        var opts = settingsStore.CurrentOptions;
        var sessionLifetime = TimeSpan.FromMinutes(Math.Max(1, opts.Tunnel.DefaultSessionExpiryMinutes));
        string? scopedRepo = null;

        if (opts.GitHubOAuth.GuestMode == GuestAuthMode.InviteAndGitHubOAuth)
        {
            if (!inviteService.TryRedeemInviteForSession(verified.Value.PairedInviteToken, sessionLifetime, out _, out var invitePrincipal))
            {
                return ForbiddenError("Valid invitation token is also required alongside GitHub OAuth.");
            }

            scopedRepo = invitePrincipal.ScopedRepository;
        }

        var (sessionToken, principal) = inviteService.CreateOAuthGuestSession(verified.Value.GitHubLogin, sessionLifetime, scopedRepo);
        WebRequestAuthenticator.WriteSessionCookie(context, WebRequestAuthenticator.GuestCookieName, sessionToken, principal.ExpiresAt);
        auditLog.Record(principal.Label, "auth", $"Signed in guest @{verified.Value.GitHubLogin} via GitHub OAuth.");
        return TypedResults.Redirect("/");
    }

    /// <summary>Returns the self-describing manifest for external agentic clients.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <returns>Discovery manifest JSON.</returns>
    internal static IResult HandleAgentManifest(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        ReviewerSettingsStore settingsStore,
        TunnelManager tunnelManager)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        var opts = settingsStore.CurrentOptions;
        var doc = new ServiceDiscoveryDocument(
            "PullRequestReviewer",
            caller.Role == CallerRoleKind.Owner ? "owner" : "guest",
            caller.Label,
            caller.ScopedRepository,
            opts.AllowedOrganisations,
            opts.AllowedPersonalOwners,
            opts.Agent.Kind,
            opts.AutoPublishVerifiedReviews,
            tunnelManager.Current.SupportsServerSentEvents,
            AgentEndpoints);
        return TypedResults.Json(doc, WebApiJsonContext.Default.ServiceDiscoveryDocument);
    }

    /// <summary>Searches allowed repositories with fast typeahead ranking.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="q">Search query text.</param>
    /// <param name="owner">Optional owner filter.</param>
    /// <param name="limit">Result limit.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="catalog">Repository catalog.</param>
    /// <returns>Ranked repository matches.</returns>
    internal static IResult HandleSearchRepositories(
        HttpContext context,
        string? q,
        string? owner,
        int? limit,
        WebRequestAuthenticator authenticator,
        RepositoryCatalog catalog)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        var clampedLimit = Math.Clamp(limit ?? DefaultSearchLimit, 1, MaxSearchLimit);
        var matches = catalog.Search(q, owner, clampedLimit);
        if (caller.Role == CallerRoleKind.Owner || string.IsNullOrWhiteSpace(caller.ScopedRepository))
        {
            return TypedResults.Json(matches, WebApiJsonContext.Default.IReadOnlyListRepositoryEntry);
        }

        var scoped = new List<RepositoryEntry>();
        foreach (var entry in matches)
        {
            if (WebRequestAuthenticator.CanAccessRepository(caller, entry.Owner, entry.Name))
            {
                scoped.Add(entry);
            }
        }

        return TypedResults.Json((IReadOnlyList<RepositoryEntry>)scoped, WebApiJsonContext.Default.IReadOnlyListRepositoryEntry);
    }

    /// <summary>Triggers an on-demand GitHub catalog synchronization.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="catalog">Repository catalog.</param>
    /// <param name="gitHubCli">GitHub CLI service.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Synchronized catalog snapshot.</returns>
    internal static async Task<IResult> HandleSyncRepositoriesAsync(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        RepositoryCatalog catalog,
        GitHubCliService gitHubCli,
        CancellationToken cancellationToken)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        var token = await gitHubCli.GetTokenAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = await catalog.SyncAsync(!string.IsNullOrWhiteSpace(token), cancellationToken).ConfigureAwait(false);
        return TypedResults.Json(snapshot, WebApiJsonContext.Default.RepositoryCatalogSnapshot);
    }

    /// <summary>Lists open pull requests for an allowed repository.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <param name="q">Optional filter string.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="catalog">Repository catalog.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Open pull request list.</returns>
    internal static async Task<IResult> HandleListPullRequestsAsync(
        HttpContext context,
        string owner,
        string repo,
        string? q,
        WebRequestAuthenticator authenticator,
        RepositoryCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        if (!WebRequestAuthenticator.CanAccessRepository(caller, owner, repo))
        {
            return ForbiddenError($"Your invitation is scoped to '{caller.ScopedRepository}'.");
        }

        try
        {
            var pulls = await catalog.ListOpenPullRequestsAsync(owner, repo, q, cancellationToken).ConfigureAwait(false);
            return TypedResults.Json(pulls, WebApiJsonContext.Default.IReadOnlyListGitHubPullRequestSummary);
        }
        catch (UnauthorizedRepositoryException ex)
        {
            return ForbiddenError(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Lists recent review jobs visible to the caller.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <returns>Review job summaries.</returns>
    internal static IResult HandleListReviews(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        var all = coordinator.ListJobs();
        if (caller.Role == CallerRoleKind.Owner || string.IsNullOrWhiteSpace(caller.ScopedRepository))
        {
            return TypedResults.Json(all, WebApiJsonContext.Default.IReadOnlyListReviewJobSummary);
        }

        var filtered = new List<ReviewJobSummary>();
        foreach (var job in all)
        {
            if (WebRequestAuthenticator.CanAccessRepository(caller, job.Owner, job.Repository))
            {
                filtered.Add(job);
            }
        }

        return TypedResults.Json((IReadOnlyList<ReviewJobSummary>)filtered, WebApiJsonContext.Default.IReadOnlyListReviewJobSummary);
    }

    /// <summary>Enqueues an asynchronous review job.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="request">Review request payload.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <returns>Accepted review job summary.</returns>
    internal static IResult HandleEnqueueReview(
        HttpContext context,
        TriggerReviewRequest request,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: true);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        if (!WebRequestAuthenticator.CanAccessRepository(caller, request.Owner, request.Repository))
        {
            return ForbiddenError($"Your session is restricted to '{caller.ScopedRepository}'.");
        }

        try
        {
            var summary = coordinator.Enqueue(request, caller.Label);
            return TypedResults.Json(summary, WebApiJsonContext.Default.ReviewJobSummary, statusCode: StatusCodes.Status202Accepted);
        }
        catch (UnauthorizedRepositoryException ex)
        {
            return ForbiddenError(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Enqueues a review job and awaits completion for headless agentic callers.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="request">Review request payload.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Completed review job summary.</returns>
    internal static async Task<IResult> HandleRunReviewToCompletionAsync(
        HttpContext context,
        TriggerReviewRequest request,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: true);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        if (!WebRequestAuthenticator.CanAccessRepository(caller, request.Owner, request.Repository))
        {
            return ForbiddenError($"Your session is restricted to '{caller.ScopedRepository}'.");
        }

        try
        {
            var queued = coordinator.Enqueue(request, caller.Label);
            var completed = await coordinator.WaitForCompletionAsync(queued.JobId, cancellationToken).ConfigureAwait(false);
            return TypedResults.Json(completed, WebApiJsonContext.Default.ReviewJobSummary);
        }
        catch (UnauthorizedRepositoryException ex)
        {
            return ForbiddenError(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Gets the current summary and metadata for a single review job.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <returns>Review job summary or error.</returns>
    internal static IResult HandleGetReview(
        HttpContext context,
        string jobId,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        if (!coordinator.TryGetJob(jobId, out var summary))
        {
            return TypedResults.NotFound(new ApiErrorResponse($"Review job '{jobId}' was not found."));
        }

        return WebRequestAuthenticator.CanAccessRepository(caller, summary.Owner, summary.Repository)
            ? TypedResults.Json(summary, WebApiJsonContext.Default.ReviewJobSummary)
            : ForbiddenError("Not authorized for this repository.");
    }

    /// <summary>Returns cursor-indexed delta events for polling clients and Quick Tunnels.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="afterIndex">Starting cursor index.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <returns>Event feed slice.</returns>
    internal static IResult HandleGetReviewFeed(
        HttpContext context,
        string jobId,
        int? afterIndex,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            return UnauthorizedError();
        }

        if (!coordinator.TryGetEventFeedSlice(jobId, afterIndex ?? 0, out var slice))
        {
            return TypedResults.NotFound(new ApiErrorResponse($"Review job '{jobId}' was not found."));
        }

        return WebRequestAuthenticator.CanAccessRepository(caller, slice.Summary.Owner, slice.Summary.Repository)
            ? TypedResults.Json(slice, WebApiJsonContext.Default.ReviewEventFeedSlice)
            : ForbiddenError("Not authorized for this repository.");
    }

    /// <summary>Streams real-time Server-Sent Events from the job's replay signal.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <param name="cancellationToken">Token used to cancel the stream.</param>
    /// <returns>A task representing the streaming response.</returns>
    internal static async Task HandleStreamReviewEventsAsync(
        HttpContext context,
        string jobId,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Anonymous)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!coordinator.TryGetJob(jobId, out var summary)
            || !coordinator.TryGetJobEvents(jobId, out var eventsStream))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!WebRequestAuthenticator.CanAccessRepository(caller, summary.Owner, summary.Repository))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        context.Response.Headers.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.Connection = "keep-alive";

        var channel = Channel.CreateUnbounded<ReviewJobEvent>();
        using var subscription = eventsStream.Subscribe(new ChannelEventObserver(channel.Writer));

        await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var payload = JsonSerializer.Serialize(evt, WebApiJsonContext.Default.ReviewJobEvent);
            await context.Response.WriteAsync($"data: {payload}\n\n", cancellationToken).ConfigureAwait(false);
            await context.Response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Approves and publishes a review held in <see cref="ReviewStage.AwaitingApproval"/> (owner only).</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Published review summary.</returns>
    internal static async Task<IResult> HandleApproveReviewAsync(
        HttpContext context,
        string jobId,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        try
        {
            var completed = await coordinator.ApproveAndPublishAsync(jobId, cancellationToken).ConfigureAwait(false);
            return TypedResults.Json(completed, WebApiJsonContext.Default.ReviewJobSummary);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.NotFound(new ApiErrorResponse(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Cancels an active review job (owner only).</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="jobId">Job identifier.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="coordinator">Review coordinator.</param>
    /// <returns>No-content or not-found result.</returns>
    internal static IResult HandleCancelReview(
        HttpContext context,
        string jobId,
        WebRequestAuthenticator authenticator,
        ReviewCoordinator coordinator)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        return coordinator.CancelJob(jobId)
            ? TypedResults.NoContent()
            : TypedResults.NotFound(new ApiErrorResponse($"Job '{jobId}' was not found."));
    }

    /// <summary>Returns the full administrative dashboard state (owner only).</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>Admin dashboard JSON.</returns>
    internal static IResult HandleGetAdminDashboard(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        ReviewerSettingsStore settingsStore,
        TunnelManager tunnelManager,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var opts = settingsStore.CurrentOptions;
        var redacted = RedactSecrets(opts);
        var ownerUrl = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{opts.OwnerPort}");
        var guestUrl = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{opts.GuestPort}");

        var dashboard = new AdminDashboardResponse(
            redacted,
            settingsStore.SettingsFilePath,
            ownerUrl,
            guestUrl,
            tunnelManager.Current,
            tunnelManager.ProbeProviders(),
            inviteService.ListInvites(),
            auditLog.SnapshotRecent());
        return TypedResults.Json(dashboard, WebApiJsonContext.Default.AdminDashboardResponse);
    }

    /// <summary>Persists and hot-reloads administrative settings (owner only).</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="incoming">Updated reviewer options.</param>
    /// <param name="cancellationToken">Token used to cancel the save.</param>
    /// <returns>Saved redacted options.</returns>
    internal static async Task<IResult> HandleSaveAdminSettingsAsync(
        HttpContext context,
        ReviewerOptions incoming,
        CancellationToken cancellationToken)
    {
        var services = context.RequestServices;
        var authenticator = services.GetRequiredService<WebRequestAuthenticator>();
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var settingsStore = services.GetRequiredService<ReviewerSettingsStore>();
        var catalog = services.GetRequiredService<RepositoryCatalog>();
        var coordinator = services.GetRequiredService<ReviewCoordinator>();
        var tunnelManager = services.GetRequiredService<TunnelManager>();
        var auditLog = services.GetRequiredService<SecurityAuditLog>();

        try
        {
            var merged = PreserveRedactedSecrets(settingsStore.CurrentOptions, incoming);
            var saved = await settingsStore.UpdateAndSaveAsync(merged, cancellationToken).ConfigureAwait(false);
            catalog.UpdateConfiguration(saved, settingsStore.CurrentPolicy);
            coordinator.UpdatePolicy(settingsStore.CurrentPolicy);
            coordinator.AutoPublishVerifiedReviews = saved.AutoPublishVerifiedReviews;
            tunnelManager.SetConfiguredPublicUrl(saved.Tunnel.ConfiguredPublicUrl);

            auditLog.Record(LocalOwnerActor, "admin", "Updated and saved host settings from Admin Mode.");
            return TypedResults.Json(RedactSecrets(saved), WebApiJsonContext.Default.ReviewerOptions);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Executes one-click Share Service: opens the tunnel on the guest port and mints an expiring fragment invitation.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="request">Share tunnel request.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Minted share response.</returns>
    internal static async Task<IResult> HandleAdminShareAsync(
        HttpContext context,
        ShareTunnelRequest request,
        WebRequestAuthenticator authenticator,
        ReviewerSettingsStore settingsStore,
        TunnelManager tunnelManager,
        CancellationToken cancellationToken)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var opts = settingsStore.CurrentOptions;
        var guestOrigin = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{opts.GuestPort}"));

        if (!string.IsNullOrWhiteSpace(request.PublicBaseUrl))
        {
            tunnelManager.SetConfiguredPublicUrl(request.PublicBaseUrl);
        }

        try
        {
            var label = string.IsNullOrWhiteSpace(request.GuestLabel) ? "invited-reviewer" : request.GuestLabel.Trim();
            var ttlMinutes = Math.Max(1, request.InviteExpiryMinutes ?? opts.Tunnel.DefaultInviteExpiryMinutes);
            var maxUses = Math.Max(1, request.MaxUses ?? InviteTokenService.DefaultMaxUses);

            var (tunnel, minted) = await tunnelManager.ShareServiceAsync(
                guestOrigin,
                request.Provider,
                label,
                TimeSpan.FromMinutes(ttlMinutes),
                maxUses,
                request.ScopedRepository,
                cancellationToken).ConfigureAwait(false);

            var basePublicUrl = tunnel.PublicUrl ?? request.PublicBaseUrl?.Trim().TrimEnd('/') ?? guestOrigin.ToString().TrimEnd('/');
            var fragmentLink = $"{basePublicUrl}/#invite={Uri.EscapeDataString(minted.SecretToken)}";

            var response = new ShareTunnelResponse(
                tunnel,
                minted.Descriptor,
                minted.SecretToken,
                fragmentLink,
                guestOrigin.ToString().TrimEnd('/'));
            return TypedResults.Json(response, WebApiJsonContext.Default.ShareTunnelResponse);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Opens the selected tunnel provider targeting the dedicated guest loopback port.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="request">Tunnel parameters.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="settingsStore">Settings store.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Tunnel status snapshot.</returns>
    internal static async Task<IResult> HandleAdminOpenTunnelAsync(
        HttpContext context,
        ShareTunnelRequest request,
        WebRequestAuthenticator authenticator,
        ReviewerSettingsStore settingsStore,
        TunnelManager tunnelManager,
        CancellationToken cancellationToken)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var guestOrigin = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{settingsStore.CurrentOptions.GuestPort}"));

        try
        {
            var snapshot = await tunnelManager
                .OpenAsync(guestOrigin, request.Provider, request.AutoCloseMinutes, cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(request.PublicBaseUrl))
            {
                tunnelManager.SetConfiguredPublicUrl(request.PublicBaseUrl);
                snapshot = tunnelManager.Current;
            }

            return TypedResults.Json(snapshot, WebApiJsonContext.Default.TunnelStatusSnapshot);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.BadRequest(new ApiErrorResponse(ex.Message));
        }
    }

    /// <summary>Closes the active tunnel without revoking unredeemed invites.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Stopped tunnel status.</returns>
    internal static async Task<IResult> HandleAdminCloseTunnelAsync(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        TunnelManager tunnelManager,
        CancellationToken cancellationToken)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var stopped = await tunnelManager.CloseAsync(revokeAllGuests: false, cancellationToken).ConfigureAwait(false);
        return TypedResults.Json(stopped, WebApiJsonContext.Default.TunnelStatusSnapshot);
    }

    /// <summary>Executes emergency lockdown: stops any tunnel, disables remote access and revokes all invites and sessions.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="tunnelManager">Tunnel manager.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Locked-down tunnel status.</returns>
    internal static async Task<IResult> HandleAdminLockdownAsync(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        TunnelManager tunnelManager,
        CancellationToken cancellationToken)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        var locked = await tunnelManager.CloseAsync(revokeAllGuests: true, cancellationToken).ConfigureAwait(false);
        return TypedResults.Json(locked, WebApiJsonContext.Default.TunnelStatusSnapshot);
    }

    /// <summary>Revokes a single guest invitation and any sessions derived from it.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="inviteId">Invitation identifier.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="inviteService">Invite token service.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <returns>No-content or not-found result.</returns>
    internal static IResult HandleAdminRevokeInvite(
        HttpContext context,
        string inviteId,
        WebRequestAuthenticator authenticator,
        InviteTokenService inviteService,
        SecurityAuditLog auditLog)
    {
        if (!RequireOwner(context, authenticator, out var error))
        {
            return error!;
        }

        if (!inviteService.RevokeInvite(inviteId))
        {
            return TypedResults.NotFound(new ApiErrorResponse($"Invitation '{inviteId}' was not found."));
        }

        auditLog.Record(LocalOwnerActor, "invite", $"Revoked invitation '{inviteId}'.");
        return TypedResults.NoContent();
    }

    /// <summary>Maps authentication, invitation redemption and GitHub OAuth callback routes.</summary>
    /// <param name="app">Minimal API web application.</param>
    private static void MapAuthRoutes(WebApplication app)
    {
        _ = app.MapGet("/api/auth/status", HandleAuthStatus);
        _ = app.MapPost("/api/auth/owner-session", HandleOwnerSessionExchange);
        _ = app.MapPost("/api/auth/redeem", HandleRedeemGuestInvite);
        _ = app.MapPost("/api/auth/logout", HandleLogout);
        _ = app.MapGet("/api/auth/github/login", HandleGitHubOAuthLogin);
        _ = app.MapGet("/api/auth/github/callback", HandleGitHubOAuthCallbackAsync);
    }

    /// <summary>Maps agentic manifest and fast repository/pull-request lookup routes.</summary>
    /// <param name="app">Minimal API web application.</param>
    private static void MapAgentAndRepositoryRoutes(WebApplication app)
    {
        _ = app.MapGet("/api/agent/manifest", HandleAgentManifest);
        _ = app.MapGet("/api/repositories/search", HandleSearchRepositories);
        _ = app.MapPost("/api/repositories/sync", HandleSyncRepositoriesAsync);
        _ = app.MapGet("/api/repositories/{owner}/{repo}/pulls", HandleListPullRequestsAsync);
    }

    /// <summary>Maps asynchronous and synchronous review trigger, SSE stream, feed and owner approval routes.</summary>
    /// <param name="app">Minimal API web application.</param>
    private static void MapReviewRoutes(WebApplication app)
    {
        _ = app.MapGet("/api/reviews", HandleListReviews);
        _ = app.MapPost("/api/reviews", HandleEnqueueReview);
        _ = app.MapPost("/api/agent/reviews/run", HandleRunReviewToCompletionAsync);
        _ = app.MapGet("/api/reviews/{jobId}", HandleGetReview);
        _ = app.MapGet("/api/reviews/{jobId}/feed", HandleGetReviewFeed);
        _ = app.MapGet("/api/reviews/{jobId}/events", HandleStreamReviewEventsAsync);
        _ = app.MapPost("/api/reviews/{jobId}/approve", HandleApproveReviewAsync);
        _ = app.MapPost("/api/reviews/{jobId}/cancel", HandleCancelReview);
    }

    /// <summary>Maps strictly local owner administration, settings, tunnel and invite management routes.</summary>
    /// <param name="app">Minimal API web application.</param>
    private static void MapAdminRoutes(WebApplication app)
    {
        _ = app.MapGet("/api/admin/dashboard", HandleGetAdminDashboard);
        _ = app.MapPut("/api/admin/settings", HandleSaveAdminSettingsAsync);
        _ = app.MapPost("/api/admin/share", HandleAdminShareAsync);
        _ = app.MapPost("/api/admin/tunnel/open", HandleAdminOpenTunnelAsync);
        _ = app.MapPost("/api/admin/tunnel/close", HandleAdminCloseTunnelAsync);
        _ = app.MapPost("/api/admin/lockdown", HandleAdminLockdownAsync);
        _ = app.MapDelete("/api/admin/invites/{inviteId}", HandleAdminRevokeInvite);
    }

    /// <summary>Verifies that <paramref name="context"/> is an authenticated direct local owner.</summary>
    /// <param name="context">Incoming HTTP request context.</param>
    /// <param name="authenticator">Request authenticator.</param>
    /// <param name="failureResult">Populated failure result when unauthorized.</param>
    /// <returns><see langword="true"/> when caller is Owner; otherwise, <see langword="false"/>.</returns>
    private static bool RequireOwner(
        HttpContext context,
        WebRequestAuthenticator authenticator,
        out IResult? failureResult)
    {
        var caller = authenticator.ResolveCaller(context, consumeDirectInvite: false);
        if (caller.Role == CallerRoleKind.Owner)
        {
            failureResult = null;
            return true;
        }

        failureResult = caller.IsDirectLocalConnection
            ? UnauthorizedError()
            : ForbiddenError("Administrative endpoints are strictly restricted to the local PC owner interface.");
        return false;
    }

    /// <summary>Replaces stored secrets with placeholders before returning configuration JSON to the browser.</summary>
    /// <param name="source">Current reviewer options.</param>
    /// <returns>Redacted copy.</returns>
    private static ReviewerOptions RedactSecrets(ReviewerOptions source) =>
        source with
        {
            GitHubToken = string.IsNullOrWhiteSpace(source.GitHubToken) ? null : RedactedSecretPlaceholder,
            Tunnel = source.Tunnel with
            {
                ManagedRelayToken = string.IsNullOrWhiteSpace(source.Tunnel.ManagedRelayToken) ? null : RedactedSecretPlaceholder,
            },
            GitHubOAuth = source.GitHubOAuth with
            {
                ClientSecret = string.IsNullOrWhiteSpace(source.GitHubOAuth.ClientSecret) ? null : RedactedSecretPlaceholder,
            },
        };

    /// <summary>Restores existing secrets when the Admin UI sends back unmodified placeholder masks.</summary>
    /// <param name="existing">Existing stored options.</param>
    /// <param name="incoming">Incoming edited options.</param>
    /// <returns>Merged options.</returns>
    private static ReviewerOptions PreserveRedactedSecrets(ReviewerOptions existing, ReviewerOptions incoming) =>
        incoming with
        {
            GitHubToken = incoming.GitHubToken == RedactedSecretPlaceholder ? existing.GitHubToken : incoming.GitHubToken,
            Tunnel = incoming.Tunnel with
            {
                ManagedRelayToken = incoming.Tunnel.ManagedRelayToken == RedactedSecretPlaceholder
                    ? existing.Tunnel.ManagedRelayToken
                    : incoming.Tunnel.ManagedRelayToken,
            },
            GitHubOAuth = incoming.GitHubOAuth with
            {
                ClientSecret = incoming.GitHubOAuth.ClientSecret == RedactedSecretPlaceholder
                    ? existing.GitHubOAuth.ClientSecret
                    : incoming.GitHubOAuth.ClientSecret,
            },
        };

    /// <summary>Creates a 401 JSON error result.</summary>
    /// <returns>Unauthorized JSON result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonHttpResult<ApiErrorResponse> UnauthorizedError() =>
        TypedResults.Json(new("Authentication required."), WebApiJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>Creates a 403 JSON error result.</summary>
    /// <param name="reason">Denial reason.</param>
    /// <returns>Forbidden JSON result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonHttpResult<ApiErrorResponse> ForbiddenError(string reason) =>
        TypedResults.Json(new(reason), WebApiJsonContext.Default.ApiErrorResponse, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>Forwards observable <see cref="ReviewJobEvent"/> notifications into an async <see cref="ChannelWriter{T}"/>.</summary>
    /// <param name="writer">Destination channel writer.</param>
    private sealed class ChannelEventObserver(ChannelWriter<ReviewJobEvent> writer) : IObserver<ReviewJobEvent>
    {
        /// <inheritdoc />
        public void OnNext(ReviewJobEvent value) => _ = writer.TryWrite(value);

        /// <inheritdoc />
        public void OnError(Exception error) => _ = writer.TryComplete(error);

        /// <inheritdoc />
        public void OnCompleted() => _ = writer.TryComplete();
    }
}
