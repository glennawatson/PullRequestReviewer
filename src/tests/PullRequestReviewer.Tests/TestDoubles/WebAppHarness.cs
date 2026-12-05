// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Runs the real web pipeline on a <see cref="TestServer"/>, setting the local port per request so both listeners can be exercised.</summary>
[DebuggerDisplay("WebAppHarness")]
internal sealed class WebAppHarness : IAsyncDisposable
{
    /// <summary>Temporary folder for settings and invites.</summary>
    private readonly string _tempDir;

    /// <summary>Built application.</summary>
    private readonly WebApplication _app;

    /// <summary>Settings store.</summary>
    private readonly ReviewerSettingsStore _store;

    /// <summary>Initializes a new instance of the <see cref="WebAppHarness"/> class.</summary>
    /// <param name="tempDir">Temporary folder.</param>
    /// <param name="app">Built application.</param>
    /// <param name="store">Settings store.</param>
    /// <param name="inviteGate">Invite gate.</param>
    /// <param name="auditLog">Audit log.</param>
    /// <param name="cli">Scripted CLIs.</param>
    private WebAppHarness(string tempDir, WebApplication app, ReviewerSettingsStore store, InviteGate inviteGate, SecurityAuditLog auditLog, ScriptedGitHubCli cli)
    {
        _tempDir = tempDir;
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

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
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
    internal static async Task<WebAppHarness> StartAsync(CancellationToken cancellationToken)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"prr-web-{Guid.NewGuid():N}");
        var seed = ReviewerSettings.Default with { AllowedOwners = ["reactiveui"], GitHubToken = "tok" };
        var store = new ReviewerSettingsStore(seed, Path.Combine(tempDir, "settings.json"));
        var inviteGate = new InviteGate(TimeProvider.System, Path.Combine(tempDir, "invites.json"));
        var auditLog = new SecurityAuditLog(TimeProvider.System);
        var cli = new ScriptedGitHubCli();

        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        Program.ConfigureHost(builder, store, inviteGate, auditLog);
        _ = builder.Services.AddSingleton<IProcessRunner>(cli.CreateRunner());

        var app = builder.Build();
        Program.ConfigurePipeline(app);
        await app.StartAsync(cancellationToken);
        return new(tempDir, app, store, inviteGate, auditLog, cli);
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
}
