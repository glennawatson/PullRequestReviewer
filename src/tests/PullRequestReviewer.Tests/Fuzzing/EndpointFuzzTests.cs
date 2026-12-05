// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Claims;
using CsCheck;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Endpoints;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that call each endpoint handler directly, as any caller with any arguments, including ones the access checks stop first.</summary>
[DebuggerDisplay("EndpointFuzzTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class EndpointFuzzTests
{
    /// <summary>Sequences tried. Each one starts the whole app, so keep this modest.</summary>
    private const long Sequences = 40;

    /// <summary>Most calls in one sequence.</summary>
    private const int MaxSteps = 20;

    /// <summary>Highest pull request number tried.</summary>
    private const int MaxPullNumber = 200;

    /// <summary>Weight of a valid name against any text.</summary>
    private const int ValidWeight = 3;

    /// <summary>Listener ports the app uses.</summary>
    private static readonly ListenerPorts Ports = new(WebAppHarness.OwnerPort, WebAppHarness.GuestPort);

    /// <summary>What one call does.</summary>
    private enum CallKind
    {
        /// <summary>Ask for a review.</summary>
        TriggerReview = 0,

        /// <summary>Read the owner status.</summary>
        AdminStatus = 1,

        /// <summary>Sign out.</summary>
        Logout = 2,

        /// <summary>Post the sign-in form.</summary>
        Redeem = 3,
    }

    /// <summary>Who makes the call.</summary>
    private enum Caller
    {
        /// <summary>The owner.</summary>
        Owner = 0,

        /// <summary>A collaborator.</summary>
        Alice = 1,

        /// <summary>Another collaborator.</summary>
        Bob = 2,

        /// <summary>Nobody signed in.</summary>
        Nobody = 3,
    }

    /// <summary>Port a call arrives on.</summary>
    private enum FuzzPort
    {
        /// <summary>The owner listener.</summary>
        Owner = 0,

        /// <summary>The collaborator listener.</summary>
        Guest = 1,

        /// <summary>Neither listener.</summary>
        Other = 2,
    }

    /// <summary>Verifies every handler maps any call to a documented answer, and only the owner and signed-in callers get one that succeeds.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Handlers_AnyCall_AnswerOnlyAllowedCallers(CancellationToken cancellationToken)
    {
        var name = Gen.Frequency((ValidWeight, Gen.OneOf("reactiveui", "glennawatson", "ReactiveUI")), (1, FuzzInputs.Text));
        var anyTarget = Gen.Select(name, name, Gen.Int[-1, MaxPullNumber], static (owner, repository, number) => new PullRequestTarget(owner, repository, number));

        // Mostly allowed targets, so one collaborator often asks twice and meets the limits.
        var target = Gen.Frequency((ValidWeight, Gen.Int[1, MaxPullNumber].Select(static n => new PullRequestTarget("reactiveui", "ReactiveUI", n))), (1, anyTarget));
        var step = Gen.Select(
            Gen.Enum<CallKind>(),
            Gen.Enum<Caller>(),
            target,
            Gen.Enum<FuzzPort>(),
            FuzzInputs.Text,
            static (kind, caller, pull, port, text) => new Step(kind, caller, pull, port, text));
        await step.Array[1, MaxSteps].SampleAsync(async sequence => await RunSequenceAsync(sequence, cancellationToken), iter: Sequences, threads: 1);
    }

    /// <summary>Runs one sequence of calls while reviews are held running, so the busy limits can be reached.</summary>
    /// <param name="sequence">Calls.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunSequenceAsync(Step[] sequence, CancellationToken cancellationToken)
    {
        await using var harness = await WebAppHarness.StartAsync(cancellationToken);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Cli.AgentGate = hold.Task;
        var services = harness.Services;
        var dispatcher = services.GetRequiredService<PullRequestReviewDispatcher>();
        var store = services.GetRequiredService<ReviewerSettingsStore>();
        var tunnelHost = services.GetRequiredService<TunnelHost>();
        try
        {
            foreach (var step in sequence)
            {
                var context = BuildContext(step);
                await CallAsync(step, context, harness.InviteGate, dispatcher, store, tunnelHost, harness);
            }
        }
        finally
        {
            _ = hold.TrySetResult();
        }
    }

    /// <summary>Makes one call and checks the answer.</summary>
    /// <param name="step">Call.</param>
    /// <param name="context">Request context.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="dispatcher">Review dispatcher.</param>
    /// <param name="store">Settings store.</param>
    /// <param name="tunnelHost">Tunnel host.</param>
    /// <param name="harness">Running app.</param>
    /// <returns>A task that completes when the answer has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when a caller gets an answer it should not.</exception>
    private static async Task CallAsync(
        Step step,
        HttpContext context,
        InviteGate inviteGate,
        PullRequestReviewDispatcher dispatcher,
        ReviewerSettingsStore store,
        TunnelHost tunnelHost,
        WebAppHarness harness)
    {
        switch (step.Kind)
        {
            case CallKind.TriggerReview:
            {
                var result = WebEndpoints.TriggerReview(step.Target, context, dispatcher).Result;
                var allowed = result switch
                {
                    UnauthorizedHttpResult => step.Caller == Caller.Nobody,
                    ProblemHttpResult problem => problem.StatusCode is StatusCodes.Status400BadRequest or StatusCodes.Status403Forbidden or StatusCodes.Status429TooManyRequests,
                    _ => step.Caller != Caller.Nobody,
                };
                Require(allowed, step, result);
                break;
            }

            case CallKind.AdminStatus:
            {
                var result = WebEndpoints.GetAdminStatus(context, inviteGate, store, tunnelHost).Result;
                Require(result is StatusCodeHttpResult { StatusCode: StatusCodes.Status403Forbidden } != (step.Caller == Caller.Owner), step, result);
                break;
            }

            case CallKind.Logout:
            {
                var result = WebEndpoints.LogoutGuest(context, inviteGate, Ports, harness.Services.GetRequiredService<SecurityAuditLog>());
                Require(result.Url == "/", step, result);
                break;
            }

            default:
            {
                // An odd number adds an escaped null character, which the form reader refuses.
                var token = Uri.EscapeDataString(FuzzHttp.WellFormed(step.Text));
                var tail = int.IsOddInteger(step.Target.PullNumber) ? "%00" : string.Empty;
                RequestBodies.Set(context.Request, "application/x-www-form-urlencoded", $"token={token}{tail}");
                var result = await WebEndpoints.RedeemInviteFormAsync(context, inviteGate, Ports, harness.Services.GetRequiredService<SecurityAuditLog>(), TimeProvider.System);
                Require(result.Url is "/" or "/?inviteError=1" && context.Response.Headers.SetCookie.Count == 0, step, result);
                break;
            }
        }
    }

    /// <summary>Builds the request context a call arrives with.</summary>
    /// <param name="step">Call.</param>
    /// <returns>The context.</returns>
    private static DefaultHttpContext BuildContext(Step step)
    {
        var context = new DefaultHttpContext();
        context.Connection.LocalPort = step.Port switch
        {
            FuzzPort.Owner => WebAppHarness.OwnerPort,
            FuzzPort.Guest => WebAppHarness.GuestPort,
            _ => 0,
        };
        context.Request.Host = new("localhost");
        context.Request.Method = "POST";
        context.Request.Headers.Cookie = $"{RequestAccessHelpers.SessionCookieName}={Uri.EscapeDataString(FuzzHttp.WellFormed(step.Text))}";
        context.User = step.Caller switch
        {
            Caller.Owner => RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner),
            Caller.Alice => RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, "alice", "inv-alice", "hash-alice")),
            Caller.Bob => RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, "bob", "inv-bob", "hash-bob")),
            _ => new ClaimsPrincipal(),
        };
        return context;
    }

    /// <summary>Fails when a rule does not hold.</summary>
    /// <param name="holds">Whether the rule holds.</param>
    /// <param name="step">Call.</param>
    /// <param name="result">Answer.</param>
    /// <exception cref="InvalidDataException">Thrown when the rule does not hold.</exception>
    private static void Require(bool holds, Step step, object result)
    {
        if (!holds)
        {
            throw new InvalidDataException($"{step.Kind} by {step.Caller} on {step.Port} for {step.Target} answered {result}");
        }
    }

    /// <summary>One generated call.</summary>
    /// <param name="Kind">Which handler.</param>
    /// <param name="Caller">Who calls.</param>
    /// <param name="Target">Pull request target.</param>
    /// <param name="Port">Port it arrives on.</param>
    /// <param name="Text">Text for the cookie and sign-in token.</param>
    [DebuggerDisplay("{Kind} {Caller}")]
    private sealed record Step(CallKind Kind, Caller Caller, PullRequestTarget Target, FuzzPort Port, string Text);
}
