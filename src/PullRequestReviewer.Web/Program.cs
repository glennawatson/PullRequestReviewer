// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.RateLimiting;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Components;
using PullRequestReviewer.Web.Endpoints;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.Security;
using PullRequestReviewer.Web.ViewModels;
using Splat.Microsoft.Extensions.DependencyInjection;

namespace PullRequestReviewer.Web;

/// <summary>Entry point and service wiring for the web app.</summary>
public static class Program
{
    /// <summary>Minutes before pooled GitHub HTTP connections recycle.</summary>
    private const int PooledConnectionMinutes = 5;

    /// <summary>Largest request body accepted; review requests and sign-in forms are tiny.</summary>
    private const long MaxRequestBodyBytes = 64 * 1024;

    /// <summary>Largest SignalR message a browser may send.</summary>
    private const long MaxHubMessageBytes = 32 * 1024;

    /// <summary>Most open connections across both listeners.</summary>
    private const int MaxConnections = 200;

    /// <summary>Most open WebSocket connections across both listeners.</summary>
    private const int MaxUpgradedConnections = 100;

    /// <summary>Most sign-in attempts per minute across all collaborators.</summary>
    private const int RedeemAttemptsPerMinute = 10;

    /// <summary>Most requests per minute across all collaborators.</summary>
    private const int GuestRequestsPerMinute = 600;

    /// <summary>Disconnected pages kept for reconnection.</summary>
    private const int MaxRetainedDisconnectedCircuits = 20;

    /// <summary>Minutes a disconnected page is kept for reconnection.</summary>
    private const int DisconnectedCircuitMinutes = 2;

    /// <summary>Seconds a server-to-browser JavaScript call may take.</summary>
    private const int JSInteropTimeoutSeconds = 30;

    /// <summary>Runs the web app with the settings and invites saved in the user's config folder until the host stops.</summary>
    /// <param name="args">Command-line arguments passed to the ASP.NET Core host.</param>
    /// <returns>A task that completes when the app stops.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task Main(string[] args) => RunAsync(args, CancellationToken.None);

    /// <summary>Runs the web app with the settings and invites saved in the user's config folder until the host stops or <paramref name="cancellationToken"/> is cancelled.</summary>
    /// <param name="args">Command-line arguments passed to the ASP.NET Core host.</param>
    /// <param name="cancellationToken">Stops the app when cancelled.</param>
    /// <returns>A task that completes when the app stops.</returns>
    internal static async Task RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateBuilder(args);
        using var settingsStore = new ReviewerSettingsStore();
        using var inviteGate = new InviteGate(TimeProvider.System, ReviewerSettingsStore.GetDefaultInvitesPath());
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        ConfigureHost(builder, settingsStore, inviteGate, auditLog);

        var app = builder.Build();
        ConfigurePipeline(app);
        using var auditForwarding = AuditLogForwarder.Attach(auditLog, app.Services.GetRequiredService<ILoggerFactory>());

        var ports = app.Services.GetRequiredService<ListenerPorts>();
        _ = auditLog.Record(
            "server",
            "start",
            AuditOutcomes.Info,
            "owner",
            source: null,
            target: null,
            string.Create(CultureInfo.InvariantCulture, $"Owner page http://127.0.0.1:{ports.OwnerPort}, collaborator port {ports.GuestPort}"));

        await ((IHost)app).RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Configures Kestrel, DI services, and ReactiveUI Blazor integration.</summary>
    /// <param name="builder">Web application builder.</param>
    /// <param name="settingsStore">Settings store instance.</param>
    /// <param name="inviteGate">Collaborator invite gate instance.</param>
    /// <param name="auditLog">Security audit log.</param>
    internal static void ConfigureHost(
        WebApplicationBuilder builder,
        ReviewerSettingsStore settingsStore,
        InviteGate inviteGate,
        SecurityAuditLog auditLog)
    {
        var ports = ListenerPorts.FromSettings(settingsStore.Current);
        ConfigureKestrel(builder, ports);
        ConfigureLogging(builder.Logging);

        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, WebJsonContext.Default));

        _ = builder.Services
            .AddRazorComponents()
            .AddInteractiveServerComponents(static options =>
            {
                options.DetailedErrors = false;
                options.DisconnectedCircuitMaxRetained = MaxRetainedDisconnectedCircuits;
                options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(DisconnectedCircuitMinutes);
                options.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(JSInteropTimeoutSeconds);
            })
            .AddHubOptions(static options =>
            {
                options.MaximumReceiveMessageSize = MaxHubMessageBytes;
                options.MaximumParallelInvocationsPerClient = 1;
                options.EnableDetailedErrors = false;
            });

        _ = builder.Services.AddCascadingAuthenticationState();
        _ = builder.Services.AddAuthorizationCore();
        _ = builder.Services.AddScoped<AuthenticationStateProvider, SessionRevalidatingAuthenticationStateProvider>();
        _ = builder.Services.AddSingleton<GuestCircuitLimiter>();
        _ = builder.Services.AddScoped<CircuitHandler, GuestCircuitHandler>();
        AddRateLimits(builder.Services, ports);

        RegisterReviewerServices(builder.Services, settingsStore, inviteGate, auditLog, ports);

        builder.Services.UseMicrosoftDependencyResolver();

        _ = RxAppBuilder.CreateReactiveUIBuilder()
            .WithBlazor()
            .BuildApp();
    }

    /// <summary>Configures middleware, Minimal API endpoints, and interactive Blazor Server routing.</summary>
    /// <param name="app">Built web application.</param>
    internal static void ConfigurePipeline(WebApplication app)
    {
        _ = app.UseMiddleware<SecurityHeadersMiddleware>();
        _ = app.UseMiddleware<CallerAccessMiddleware>();
        _ = app.UseStaticFiles();
        _ = app.UseRateLimiter();
        _ = app.UseAntiforgery();

        WebEndpoints.MapReviewerEndpoints(app);
        var manifestPath = Path.Combine(AppContext.BaseDirectory, $"{typeof(Program).Assembly.GetName().Name}.staticwebassets.endpoints.json");
        if (File.Exists(manifestPath))
        {
            _ = app.MapStaticAssets(manifestPath);
        }

        _ = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    }

    /// <summary>
    /// Binds both listeners to loopback, or to every interface inside a container so published ports can reach them.
    /// These calls override <c>ASPNETCORE_URLS</c>, so no setting can expose another interface.
    /// </summary>
    /// <param name="builder">Web application builder.</param>
    /// <param name="ports">Owner and collaborator ports.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ConfigureKestrel(WebApplicationBuilder builder, ListenerPorts ports) =>
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
            options.Limits.MaxConcurrentConnections = MaxConnections;
            options.Limits.MaxConcurrentUpgradedConnections = MaxUpgradedConnections;

            // Container loopback is private to the container, so publishing a port needs every interface. Roles still
            // come from the local port, and the owner port still refuses any Host that is not localhost.
            if (IsRunningInContainer())
            {
                options.ListenAnyIP(ports.OwnerPort);
                options.ListenAnyIP(ports.GuestPort);
                return;
            }

            options.ListenLocalhost(ports.OwnerPort);
            options.ListenLocalhost(ports.GuestPort);
        });

    /// <summary>Checks the <c>DOTNET_RUNNING_IN_CONTAINER</c> flag that the official .NET container images set.</summary>
    /// <returns><see langword="true"/> inside a .NET container image.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRunningInContainer() =>
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Uses the standard logging providers: structured JSON on the console (captured by systemd, launchd, a service
    /// manager or a shell redirect), the debugger output, and EventSource for <c>dotnet-trace</c> and OpenTelemetry
    /// collectors. Audit entries are always written, whatever level other categories use.
    /// </summary>
    /// <param name="logging">Logging builder.</param>
    private static void ConfigureLogging(ILoggingBuilder logging)
    {
        _ = logging.ClearProviders();
        _ = logging.AddJsonConsole(static options =>
        {
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "O";
        });
        _ = logging.AddDebug();
        _ = logging.AddEventSourceLogger();
        _ = logging.AddFilter(AuditLogForwarder.CategoryName, LogLevel.Information);
    }

    /// <summary>Limits sign-in attempts and collaborator traffic. The owner port is never limited.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="ports">Owner and collaborator ports.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddRateLimits(IServiceCollection services, ListenerPorts ports) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Tunnelled requests all come from the tunnel client on loopback, so per-address buckets would not
            // separate callers; one shared bucket still caps guessing and flooding.
            _ = options.AddFixedWindowLimiter(WebEndpoints.RedeemRateLimitPolicy, static limiter =>
            {
                limiter.PermitLimit = RedeemAttemptsPerMinute;
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.QueueLimit = 0;
            });

            // CallerAccessMiddleware runs first and sets the user, so each invite gets its own bucket and one
            // collaborator cannot use up the allowance of the others. Signed-out callers share one bucket.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RequestAccessHelpers.IsOwnerListener(context, ports)
                    ? RateLimitPartition.GetNoLimiter("owner")
                    : RateLimitPartition.GetFixedWindowLimiter(
                        $"guest:{context.User.FindFirst(RequestAccessHelpers.InviteIdClaimType)?.Value ?? "anonymous"}",
                        static _ => new() { PermitLimit = GuestRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

    /// <summary>Registers core singletons and scoped ReactiveUI view models.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="settingsStore">Loaded settings store.</param>
    /// <param name="inviteGate">Loaded invite gate.</param>
    /// <param name="auditLog">Security audit log.</param>
    /// <param name="ports">Owner and collaborator ports.</param>
    private static void RegisterReviewerServices(
        IServiceCollection services,
        ReviewerSettingsStore settingsStore,
        InviteGate inviteGate,
        SecurityAuditLog auditLog,
        ListenerPorts ports)
    {
        _ = services.AddSingleton(TimeProvider.System);
        _ = services.AddSingleton(settingsStore);
        _ = services.AddSingleton(inviteGate);
        _ = services.AddSingleton(auditLog);
        _ = services.AddSingleton(ports);
        _ = services.AddSingleton<IProcessRunner, SystemProcessRunner>();
        _ = services.AddSingleton<ICodingAgent, ClaudeCodeAgent>();
        _ = services.AddSingleton<ICodingAgent, CodexAgent>();
        _ = services.AddSingleton<ICodingAgent, AntigravityAgent>();

        _ = services.AddSingleton(static sp => new PullRequestReviewDispatcher(
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetServices<ICodingAgent>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<SecurityAuditLog>()));

        _ = services.AddSingleton(static sp => new TunnelHost(
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<IProcessRunner>(),
            providers: null,
            new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{sp.GetRequiredService<ListenerPorts>().GuestPort}"))));

        _ = services.AddSingleton<HttpMessageHandler>(static _ => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(PooledConnectionMinutes) });
        _ = services.AddSingleton(CreateGitHubApi);
        _ = services.AddSingleton<RepositoryIndex>();

        _ = services.AddScoped(static sp => ReviewStudioViewModel.Create(
            sp.GetRequiredService<RepositoryIndex>(),
            sp.GetRequiredService<PullRequestReviewDispatcher>(),
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<TunnelHost>()));

        _ = services.AddScoped(static sp => AdminViewModel.Create(
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<RepositoryIndex>(),
            sp.GetRequiredService<PullRequestReviewDispatcher>(),
            sp.GetRequiredService<TunnelHost>(),
            sp.GetRequiredService<InviteGate>(),
            sp.GetRequiredService<SecurityAuditLog>()));
    }

    /// <summary>Creates the compile-time generated <see cref="IGitHubApi"/> Refit client.</summary>
    /// <param name="serviceProvider">Root service provider.</param>
    /// <returns>Configured <see cref="IGitHubApi"/>.</returns>
    private static IGitHubApi CreateGitHubApi(IServiceProvider serviceProvider)
    {
        var store = serviceProvider.GetRequiredService<ReviewerSettingsStore>();
        var runner = serviceProvider.GetRequiredService<IProcessRunner>();
        var clock = serviceProvider.GetRequiredService<TimeProvider>();
        var (api, _) = GitHubClientHelpers.CreateClient(
            serviceProvider.GetRequiredService<HttpMessageHandler>(),
            ct => GitHubClientHelpers.ResolveTokenAsync(store.Current, runner, ct),
            clock);
        return api;
    }
}
