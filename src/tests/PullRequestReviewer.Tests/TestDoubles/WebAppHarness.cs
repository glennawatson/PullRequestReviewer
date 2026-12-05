// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web;
using Splat;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Runs the real web pipeline on a <see cref="TestServer"/>, setting the local port per request so both listeners can be exercised.</summary>
[DebuggerDisplay("WebAppHarness")]
internal sealed class WebAppHarness : IAsyncDisposable
{
    /// <summary>One repository as GitHub returns it.</summary>
    private const string RepositoryJson =
        """{"name":"ReactiveUI","full_name":"reactiveui/ReactiveUI","owner":{"login":"reactiveui"},"description":"MVVM framework","private":false}""";

    /// <summary>A private repository as GitHub returns it.</summary>
    private const string PrivateRepositoryJson =
        """{"name":"Secret","full_name":"reactiveui/Secret","owner":{"login":"reactiveui"},"description":"Private work","private":true}""";

    /// <summary>One open pull request.</summary>
    private const string PullRequestJson =
        """{"number":77,"title":"Fix scheduler","draft":true,"user":{"login":"alice"},"head":{"ref":"fix","sha":"abc"},"base":{"ref":"main","sha":"def"}}""";

    /// <summary>Temporary folder for settings and invites.</summary>
    private readonly string _tempDir;

    /// <summary>Built application.</summary>
    private readonly WebApplication _app;

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _store;

    /// <summary>Process-wide locator in use before the app replaced it with its own service provider.</summary>
    private readonly IDependencyResolver _previousLocator;

    /// <summary>Initializes a new instance of the <see cref="WebAppHarness"/> class.</summary>
    /// <param name="tempDir">Temporary folder.</param>
    /// <param name="app">Built application.</param>
    /// <param name="store">Settings store.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="auditLog">Audit log.</param>
    /// <param name="cli">Scripted CLIs.</param>
    /// <param name="previousLocator">Locator to restore when the app stops.</param>
    private WebAppHarness(string tempDir, WebApplication app, ReviewerSettingsStore store, InviteGate inviteGate, SecurityAuditLog auditLog, ScriptedGitHubCli cli, IDependencyResolver previousLocator)
    {
        _tempDir = tempDir;
        _previousLocator = previousLocator;
        _app = app;
        _store = store;
        InviteGate = inviteGate;
        AuditLog = auditLog;
        Cli = cli;
        AuditEntries = [];
        _ = auditLog.Entries.Subscribe(AuditEntries.Add);
    }

    /// <summary>Gets the owner port.</summary>
    public static int OwnerPort => ReviewerSettings.DefaultListenPort;

    /// <summary>Gets the collaborator port.</summary>
    public static int GuestPort => ReviewerSettings.DefaultGuestListenPort;

    /// <summary>Gets the invite gate.</summary>
    public InviteGate InviteGate { get; }

    /// <summary>Gets the audit log.</summary>
    public SecurityAuditLog AuditLog { get; }

    /// <summary>Gets audit entries recorded so far.</summary>
    public List<AuditEntry> AuditEntries { get; }

    /// <summary>Gets the scripted CLIs.</summary>
    public ScriptedGitHubCli Cli { get; }

    /// <summary>Gets the application services.</summary>
    public IServiceProvider Services => _app.Services;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();

        // The app points the global locator at its own service provider, which is now disposed.
        AppLocator.SetLocator(_previousLocator);
        InviteGate.Dispose();
        AuditLog.Dispose();
        _store.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    /// <summary>Builds and starts the application.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Started harness.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<WebAppHarness> StartAsync(CancellationToken cancellationToken) => StartAsync([], cancellationToken);

    /// <summary>Builds and starts the application, with long-lived processes printing <paramref name="daemonLines"/>.</summary>
    /// <param name="daemonLines">Lines a started process prints, such as a tunnel announcing its address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Started harness.</returns>
    internal static async Task<WebAppHarness> StartAsync(IReadOnlyList<string> daemonLines, CancellationToken cancellationToken)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"prr-web-{Guid.NewGuid():N}");
        var seed = ReviewerSettings.Default with { AllowedOwners = ["reactiveui"], GitHubToken = "tok" };
        var store = new ReviewerSettingsStore(seed, Path.Combine(tempDir, "settings.json"));
        var inviteGate = new InviteGate(TimeProvider.System, Path.Combine(tempDir, "invites.json"));
        var auditLog = new SecurityAuditLog(TimeProvider.System);
        var cli = new ScriptedGitHubCli();

        var previousLocator = AppLocator.GetLocator();

        // Running from the build folder, the host needs the app's own name and the static web assets map to find the framework files.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = RealServerHost.FindWebProject(), ApplicationName = typeof(Program).Assembly.GetName().Name });
        _ = builder.WebHost.UseTestServer();
        _ = builder.WebHost.UseStaticWebAssets();
        Program.ConfigureHost(builder, store, inviteGate, auditLog);
        _ = builder.Services.AddSingleton<IProcessRunner>(cli.CreateRunner(daemonLines));
        _ = builder.Services.AddSingleton<HttpMessageHandler>(new StubHttpMessageHandler(AnswerGitHub));

        var app = builder.Build();
        Program.ConfigurePipeline(app);
        await app.StartAsync(cancellationToken);
        return new(tempDir, app, store, inviteGate, auditLog, cli, previousLocator);
    }

    /// <summary>Sends one request.</summary>
    /// <param name="port">Local port the request "arrives" on.</param>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Path and query.</param>
    /// <param name="configure">Optional extra request setup.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The completed context.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<HttpContext> SendAsync(int port, string method, string path, Action<HttpRequest>? configure, CancellationToken cancellationToken) =>
        _app.GetTestServer().SendAsync(
            context =>
            {
                context.Connection.LocalPort = port;
                context.Request.Method = method;
                context.Request.Scheme = "http";
                context.Request.Host = port == OwnerPort ? new("127.0.0.1", port) : new("demo.trycloudflare.com");
                var query = path.IndexOf('?', StringComparison.Ordinal);
                context.Request.Path = query < 0 ? path : path[..query];
                context.Request.QueryString = query < 0 ? QueryString.Empty : new(path[query..]);
                configure?.Invoke(context.Request);
            },
            cancellationToken);

    /// <summary>Redeems <paramref name="inviteToken"/> on the guest port and returns the issued cookie pair.</summary>
    /// <param name="inviteToken">Invite token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The completed context.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<HttpContext> RedeemAsync(string inviteToken, CancellationToken cancellationToken) =>
        SendAsync(
            GuestPort,
            "POST",
            "/auth/redeem",
            request =>
            {
                request.ContentType = "application/x-www-form-urlencoded";
                request.Body = new MemoryStream(Encoding.UTF8.GetBytes($"token={Uri.EscapeDataString(inviteToken)}"));
            },
            cancellationToken);

    /// <summary>Answers GitHub calls made with the saved token: one repository, and one open draft pull request in it.</summary>
    /// <param name="request">Request.</param>
    /// <returns>Status and JSON body.</returns>
    private static (HttpStatusCode Status, string Json) AnswerGitHub(HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.Parameter != "tok")
        {
            return (HttpStatusCode.Unauthorized, "{}");
        }

        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/pulls", StringComparison.Ordinal))
        {
            return (HttpStatusCode.OK, $"[{PullRequestJson}]");
        }

        if (path.StartsWith("/repos/", StringComparison.Ordinal))
        {
            return (HttpStatusCode.OK, path.EndsWith("/Secret", StringComparison.Ordinal) ? PrivateRepositoryJson : RepositoryJson);
        }

        return (HttpStatusCode.OK, $"[{RepositoryJson},{PrivateRepositoryJson}]");
    }
}
