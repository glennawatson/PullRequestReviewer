// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Tests;

/// <summary>Verifies Minimal API admin/guest isolation, Share workflow, and the Refit agentic client end-to-end.</summary>
public sealed class ReviewerWebApiTests
{
    /// <summary>Sample pull request number under review.</summary>
    private const int SamplePullNumber = 12;

    /// <summary>Auto-close minutes requested during Share.</summary>
    private const int AutoCloseMinutes = 30;

    /// <summary>Invite expiry minutes requested during Share.</summary>
    private const int InviteMinutes = 15;

    /// <summary>Maximum invite redemptions requested during Share.</summary>
    private const int InviteMaxUses = 3;

    /// <summary>Verifies that tunneled requests cannot access Admin endpoints, while invited agentic clients can run verified reviews via Refit.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AgenticApiAndAdminIsolation_OwnerSharesInvite_GuestAgentRunsVerifiedReviewAndCannotHitAdmin(
        CancellationToken cancellationToken)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"prr-webtest-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempDir);
        using var stubGhHttp = CreateStubGitHubHttpClient();
        var app = CreateTestWebApplication(Path.Combine(tempDir, "owner-settings.json"), stubGhHttp);

        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await VerifyOwnerShareAndGuestReviewAsync(app, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await app.StopAsync(cancellationToken).ConfigureAwait(false);
                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Runs owner Share, verifies tunnel header rejection on Admin routes, and runs a guest Refit review.</summary>
    /// <param name="app">Running test application.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the assertions.</returns>
    private static async Task VerifyOwnerShareAndGuestReviewAsync(WebApplication app, CancellationToken cancellationToken)
    {
        var ownerToken = app.Services.GetRequiredService<InviteTokenService>().OwnerBootstrapToken;

        using var ownerHttp = app.GetTestClient();
        ownerHttp.BaseAddress = new("http://127.0.0.1:5179");
        ownerHttp.DefaultRequestHeaders.Authorization = new("Bearer", ownerToken);

        var sharePayload = new ShareTunnelRequest(
            TunnelProviderKind.External,
            AutoCloseMinutes,
            "https://reviewer.ngrok-free.dev",
            "ci-agent",
            InviteMinutes,
            InviteMaxUses,
            "glennawatson/HyperPDFLibrary");

        using var shareResp = await ownerHttp.PostAsJsonAsync(
            "/api/admin/share",
            sharePayload,
            WebApiJsonContext.Default.ShareTunnelRequest,
            cancellationToken).ConfigureAwait(false);

        await Assert.That(shareResp.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var shareResult = await shareResp.Content.ReadFromJsonAsync(
            WebApiJsonContext.Default.ShareTunnelResponse,
            cancellationToken).ConfigureAwait(false);

        await Assert.That(shareResult).IsNotNull();
        await Assert.That(shareResult!.ShareableFragmentUrl).Contains("#invite=prr_");

        using var tunneledAdminAttempt = app.GetTestClient();
        tunneledAdminAttempt.BaseAddress = new("http://127.0.0.1:5179");
        tunneledAdminAttempt.DefaultRequestHeaders.Authorization = new("Bearer", ownerToken);
        tunneledAdminAttempt.DefaultRequestHeaders.Add("Cf-Connecting-Ip", "203.0.113.10");

        using var blockedAdminResp = await tunneledAdminAttempt
            .GetAsync(new Uri("/api/admin/dashboard", UriKind.Relative), cancellationToken)
            .ConfigureAwait(false);
        await Assert.That(blockedAdminResp.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);

        using var guestHttp = app.GetTestClient();
        guestHttp.BaseAddress = new("http://127.0.0.1:5180");
        guestHttp.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        var agentApi = ReviewerRefitFactory.CreateReviewerApi(guestHttp, shareResult.RawInviteToken!);
        var manifest = await agentApi.GetAgentManifestAsync(cancellationToken).ConfigureAwait(false);
        await Assert.That(manifest.CallerRole).IsEqualTo("guest");
        await Assert.That(manifest.ScopedRepository).IsEqualTo("glennawatson/HyperPDFLibrary");

        var completed = await agentApi.RunReviewToCompletionAsync(
            new("glennawatson", "HyperPDFLibrary", SamplePullNumber),
            cancellationToken).ConfigureAwait(false);

        await Assert.That(completed.Stage).IsEqualTo(ReviewStage.Completed);
        await Assert.That(completed.VerificationPassed).IsTrue();
        await Assert.That(completed.PublishedReviewUrl).Contains("pull/12");
    }

    /// <summary>Builds an in-memory <see cref="TestServer"/>-backed <see cref="WebApplication"/>.</summary>
    /// <param name="settingsFile">Temporary settings JSON path.</param>
    /// <param name="stubGhHttp">Stub GitHub HTTP client.</param>
    /// <returns>Configured web application.</returns>
    private static WebApplication CreateTestWebApplication(string settingsFile, HttpClient stubGhHttp)
    {
        var stubGitHubApi = ReviewerRefitFactory.CreateGitHubApi(stubGhHttp);
        return ReviewerWebAppBuilder.BuildApplication(
            [
                $"--Reviewer:SettingsFilePath={settingsFile}",
                "--Reviewer:AllowedPersonalOwners:0=glennawatson",
                "--URLS=http://127.0.0.1:0",
            ],
            builder =>
            {
                _ = builder.WebHost.UseTestServer();
                _ = builder.Services.RemoveAll<IGitHubApi>();
                _ = builder.Services.AddSingleton(stubGitHubApi);
                _ = builder.Services.RemoveAll<ICommandRunner>();
                _ = builder.Services.AddSingleton<ICommandRunner>(new StubReviewCommandRunner());
            });
    }

    /// <summary>Creates a stub <see cref="HttpClient"/> serving GitHub pull request responses.</summary>
    /// <returns>Stub HTTP client.</returns>
    private static HttpClient CreateStubGitHubHttpClient() =>
        new(new StubGitHubHandler()) { BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress };

    /// <summary>Stub GitHub API handler returning a clean non-dependency PR.</summary>
    private sealed class StubGitHubHandler : HttpMessageHandler
    {
        /// <summary>JSON media type header value.</summary>
        private const string JsonMediaType = "application/json";

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string pullJson =
                """
                {"number":12,"title":"fix: handle empty PDF stream","state":"open","user":{"login":"contributor"},
                "html_url":"https://github.com/glennawatson/HyperPDFLibrary/pull/12","labels":[],
                "head":{"ref":"fix/empty-stream","sha":"1111"},"base":{"ref":"main","sha":"2222"}}
                """;
            var path = request.RequestUri!.AbsolutePath;
            var body = path.EndsWith("/pulls/12", StringComparison.Ordinal) ? pullJson : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, JsonMediaType) });
        }
    }

    /// <summary>Stub CLI runner simulating <c>claude</c> draft/verify and <c>gh pr review</c>.</summary>
    private sealed class StubReviewCommandRunner : ICommandRunner
    {
        /// <inheritdoc/>
        public async Task<CommandResult> RunAsync(CommandRequest request, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            if (request.FileName == "claude" && request.WorkingDirectory is not null)
            {
                var draft = Path.Combine(request.WorkingDirectory, "draft-review.md");
                var verified = Path.Combine(request.WorkingDirectory, "verified-review.md");
                var target = !File.Exists(draft) ? draft : verified;
                var text = !File.Exists(draft)
                    ? "VERDICT: COMMENT\nLooks clean; stream bounds verified."
                    : "VERIFICATION_STATUS: PASS\nVERDICT: COMMENT\nLooks clean; stream bounds verified.";

                await File.WriteAllTextAsync(target, text, cancellationToken).ConfigureAwait(false);
                return new(0, "ok", string.Empty);
            }

            return request.FileName == "gh" && request.Arguments is ["pr", "view", ..]
                ? new(0, """{"url":"https://github.com/glennawatson/HyperPDFLibrary/pull/12#pullrequestreview-99"}""", string.Empty)
                : new(0, "gho_stub", string.Empty);
        }

        /// <inheritdoc/>
        public Task<IRunningProcess> StartLongRunningAsync(CommandRequest request, Action<string> onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
