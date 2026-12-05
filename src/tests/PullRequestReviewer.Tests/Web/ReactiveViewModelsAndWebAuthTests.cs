// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="ReviewStudioViewModel"/>, <see cref="AdminViewModel"/>, and localhost/tunnel HTTP isolation.</summary>
[DebuggerDisplay("ReactiveViewModelsAndWebAuthTests")]
public sealed class ReactiveViewModelsAndWebAuthTests
{
    /// <summary>Allowed GitHub org used across view model and web tests.</summary>
    private const string AllowedOrg = "reactiveui";

    /// <summary>Owner login added through <see cref="AdminViewModel"/>.</summary>
    private const string AddedOwner = "glennawatson";

    /// <summary>Pull request number used in shorthand view model tests.</summary>
    private const int ShorthandPullNumber = 77;

    /// <summary>Pull request number used in tunneled collaborator API tests.</summary>
    private const int GuestPullNumber = 12;

    /// <summary>Verifies <see cref="ReviewStudioViewModel"/> parses shorthand reactively and streams command output.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReviewStudioViewModel_ShorthandEnteredAndCommandExecuted_DispatchesAndStreamsOutput(CancellationToken cancellationToken)
    {
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-vm-{Guid.NewGuid():N}.json");
        try
        {
            var runner = new FakeProcessRunner(
                static (spec, observer) =>
                {
                    if (spec.FileName == "codex")
                    {
                        observer?.OnNext("Codex completed review.");
                    }

                    return new ProcessResult(0, string.Empty, string.Empty);
                },
                []);

            var seed = ReviewerSettings.Default with
            {
                AllowedOwners = [AllowedOrg],
                GitHubToken = "tok",
                Agent = AgentSettings.Default with { Kind = AgentKind.Codex },
            };

            using var store = new ReviewerSettingsStore(seed, tempConfig);
            using var handler = new StubHttpMessageHandler(static _ => (HttpStatusCode.OK, "[]"));
            var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"));
            using var ownedClient = httpClient;
            using var index = new RepositoryIndex(api, store, runner);
            using var dispatcher = new PullRequestReviewDispatcher(store, runner);
            await using var tunnelHost = new TunnelHost(store, runner);

            using var vm = ReviewStudioViewModel.Create(index, dispatcher, store, tunnelHost);
            await Assert.That(vm.CanStartReview).IsFalse();

            vm.SearchQuery = "reactiveui/ReactiveUI#77";
            PullRequestTarget expectedTarget = new(AllowedOrg, "ReactiveUI", ShorthandPullNumber);
            await Assert.That(vm.CanStartReview).IsTrue();
            await Assert.That(vm.DirectTarget).IsEqualTo(expectedTarget);

            var run = await vm.StartReviewCommand.Execute();
            await Assert.That(run).IsNotNull();
            await run!.Completion.WaitAsync(cancellationToken);

            await Assert.That(vm.LiveLogLines).Contains("Codex completed review.");
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }

    /// <summary>Verifies <see cref="AdminViewModel"/> executes owner, save, sharing, and invite <c>ReactiveCommand</c>s end to end.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AdminViewModel_CommandsExecuted_PersistsSettingsOpensTunnelAndMintsInviteUrl(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tempConfig = Path.Combine(Path.GetTempPath(), $"prr-admin-vm-{Guid.NewGuid():N}.json");
        try
        {
            var runner = new FakeProcessRunner(
                static (_, _) => new ProcessResult(0, string.Empty, string.Empty),
                ["https://admin-test.trycloudflare.com"]);

            using var store = new ReviewerSettingsStore(ReviewerSettings.Default, tempConfig);
            using var handler = new StubHttpMessageHandler(static _ => (HttpStatusCode.OK, "[]"));
            var (api, httpClient) = GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult(string.Empty));
            using var ownedClient = httpClient;
            using var index = new RepositoryIndex(api, store, runner);
            using var dispatcher = new PullRequestReviewDispatcher(store, runner);
            using var inviteGate = new InviteGate();
            await using var tunnelHost = new TunnelHost(store, runner);

            using var vm = AdminViewModel.Create(store, index, dispatcher, tunnelHost, inviteGate);

            vm.NewOwner = AddedOwner;
            _ = await vm.AddOwnerCommand.Execute();
            await Assert.That(vm.AllowedOwners).Contains(AddedOwner);

            var saved = await vm.SaveSettingsCommand.Execute();
            await Assert.That(saved.AllowedOwners).Contains(AddedOwner);

            var status = await vm.StartSharingCommand.Execute();
            await Assert.That(status.IsOpen).IsTrue();

            var url = await vm.MintInviteCommand.Execute();
            await Assert.That(url).StartsWith("https://admin-test.trycloudflare.com/invite/prr_");
            await Assert.That(vm.Invites.Count).IsEqualTo(1);
        }
        finally
        {
            if (File.Exists(tempConfig))
            {
                File.Delete(tempConfig);
            }
        }
    }

    /// <summary>Verifies direct localhost requests have Admin Mode access while tunneled collaborators reuse their invite link across sessions and never gain Admin Mode access.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WebPipeline_LocalOwnerVersusTunneledCollaborator_AllowsReusableInviteAndBlocksRemoteAdmin(CancellationToken cancellationToken)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"prr-web-{Guid.NewGuid():N}");
        var tempConfig = Path.Combine(tempDir, "settings.json");
        var tempInvites = Path.Combine(tempDir, "invites.json");
        try
        {
            using var store = new ReviewerSettingsStore(ReviewerSettings.Default, tempConfig);
            using var inviteGate = new InviteGate(TimeProvider.System, tempInvites);

            var builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseTestServer();

            Program.ConfigureHost(builder, store, inviteGate);
            _ = builder.Services.AddSingleton<IProcessRunner>(new FakeProcessRunner());

            await using var app = builder.Build();
            Program.ConfigurePipeline(app);

            _ = await store.SaveAsync(ReviewerSettings.Default with { AllowedOwners = [AllowedOrg], GitHubToken = "tok" }, cancellationToken);
            var (record, secretToken) = inviteGate.MintInvite("reviewer-1", lifetime: null);

            await app.StartAsync(cancellationToken);
            using var client = app.GetTestClient();

            var localAdmin = await client.GetAsync(new Uri("http://localhost/api/admin/status"), cancellationToken);
            await Assert.That(localAdmin.StatusCode).IsEqualTo(HttpStatusCode.OK);

            using var unauthedRootReq = CreateTunneledRequest(HttpMethod.Get, "/", cookie: null);
            var unauthedRootRes = await client.SendAsync(unauthedRootReq, cancellationToken);
            await Assert.That(unauthedRootRes.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);

            using var redeemReq = CreateTunneledRequest(HttpMethod.Get, $"/invite/{secretToken}", cookie: null);
            var redeemRes = await client.SendAsync(redeemReq, cancellationToken);
            await Assert.That(redeemRes.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
            var cookiePair = ExtractCookiePair(redeemRes);

            using var secondDeviceRedeemReq = CreateTunneledRequest(HttpMethod.Get, $"/invite/{secretToken}", cookie: null);
            var secondDeviceRedeemRes = await client.SendAsync(secondDeviceRedeemReq, cancellationToken);
            await Assert.That(secondDeviceRedeemRes.Headers.Location?.ToString()).IsEqualTo("/");

            using var guestAdminReq = CreateTunneledRequest(HttpMethod.Get, "/api/admin/status", cookiePair);
            var guestAdminRes = await client.SendAsync(guestAdminReq, cancellationToken);
            await Assert.That(guestAdminRes.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);

            using var guestReviewReq = CreateTunneledRequest(HttpMethod.Post, "/api/reviews", cookiePair);
            PullRequestTarget guestTarget = new(AllowedOrg, "ReactiveUI", GuestPullNumber);
            guestReviewReq.Content = JsonContent.Create(guestTarget, WebJsonContext.Default.PullRequestTarget);
            var guestReviewRes = await client.SendAsync(guestReviewReq, cancellationToken);
            await Assert.That(guestReviewRes.StatusCode).IsEqualTo(HttpStatusCode.Accepted);

            _ = inviteGate.RevokeInvite(record.Id);
            using var revokedReviewReq = CreateTunneledRequest(HttpMethod.Post, "/api/reviews", cookiePair);
            revokedReviewReq.Content = JsonContent.Create(guestTarget, WebJsonContext.Default.PullRequestTarget);
            var revokedReviewRes = await client.SendAsync(revokedReviewReq, cancellationToken);
            await Assert.That(revokedReviewRes.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Extracts the first <c>name=value</c> cookie pair from a <c>Set-Cookie</c> response header.</summary>
    /// <param name="response">HTTP response containing <c>Set-Cookie</c>.</param>
    /// <returns>Cookie header value.</returns>
    private static string ExtractCookiePair(HttpResponseMessage response)
    {
        foreach (var header in response.Headers.GetValues(HeaderNames.SetCookie))
        {
            if (string.IsNullOrWhiteSpace(header))
            {
                continue;
            }

            var semiIdx = header.IndexOf(';', StringComparison.Ordinal);
            return semiIdx > 0 ? header[..semiIdx] : header;
        }

        return string.Empty;
    }

    /// <summary>Builds a simulated Cloudflare-tunneled HTTP request with an optional session cookie.</summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Relative path.</param>
    /// <param name="cookie">Optional cookie header value.</param>
    /// <returns>Configured <see cref="HttpRequestMessage"/>.</returns>
    private static HttpRequestMessage CreateTunneledRequest(HttpMethod method, string path, string? cookie)
    {
        var req = new HttpRequestMessage(method, new Uri($"http://demo.trycloudflare.com{path}"));
        req.Headers.Add("Cf-Connecting-Ip", "203.0.113.44");
        req.Headers.Add("X-Forwarded-Proto", "https");
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            req.Headers.Add(HeaderNames.Cookie, cookie);
        }

        return req;
    }
}
