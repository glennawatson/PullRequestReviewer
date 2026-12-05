// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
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

var builder = WebApplication.CreateBuilder(args);

using var settingsStore = new ReviewerSettingsStore();

using var inviteGate = new InviteGate(TimeProvider.System, ReviewerSettingsStore.GetDefaultInvitesPath());

Program.ConfigureHost(builder, settingsStore, inviteGate);

var app = builder.Build();

Program.ConfigurePipeline(app);

await app.RunAsync();

/// <summary>Explicit entry-point class declaration for <c>WebApplicationFactory</c> integration tests and service wiring.</summary>
[DebuggerDisplay("PullRequestReviewer.Web.Program")]
public sealed partial class Program
{
    /// <summary>Minutes before pooled GitHub HTTP connections recycle.</summary>
    private const int PooledConnectionMinutes = 5;

    /// <summary>Configures Kestrel listen URLs, DI services, and ReactiveUI Blazor integration.</summary>
    /// <param name="builder">Web application builder.</param>
    /// <param name="settingsStore">Settings store instance.</param>
    /// <param name="inviteGate">Collaborator invite gate instance.</param>
    internal static void ConfigureHost(
        WebApplicationBuilder builder,
        ReviewerSettingsStore settingsStore,
        InviteGate inviteGate)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))
            && string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
        {
            var port = settingsStore.Current.ListenPort > 0
                ? settingsStore.Current.ListenPort
                : ReviewerSettings.DefaultListenPort;
            _ = builder.WebHost.UseUrls(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}"));
        }

        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, WebJsonContext.Default));

        _ = builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        _ = builder.Services.AddCascadingAuthenticationState();
        RegisterReviewerServices(builder.Services, settingsStore, inviteGate);

        builder.Services.UseMicrosoftDependencyResolver();

        _ = RxAppBuilder.CreateReactiveUIBuilder()
            .WithBlazor()
            .BuildApp();
    }

    /// <summary>Configures middleware, Minimal API endpoints, and interactive Blazor Server routing.</summary>
    /// <param name="app">Built web application.</param>
    internal static void ConfigurePipeline(WebApplication app)
    {
        _ = app.UseStaticFiles();
        _ = app.UseMiddleware<InviteAuthMiddleware>();
        _ = app.UseAntiforgery();

        WebEndpoints.MapReviewerEndpoints(app);
        var manifestPath = Path.Combine(AppContext.BaseDirectory, $"{typeof(Program).Assembly.GetName().Name}.staticwebassets.endpoints.json");
        if (File.Exists(manifestPath))
        {
            _ = app.MapStaticAssets(manifestPath);
        }

        _ = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    }

    /// <summary>Registers core singletons and scoped ReactiveUI view models.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="settingsStore">Loaded settings store.</param>
    /// <param name="inviteGate">Loaded invite gate.</param>
    private static void RegisterReviewerServices(
        IServiceCollection services,
        ReviewerSettingsStore settingsStore,
        InviteGate inviteGate)
    {
        _ = services.AddSingleton(TimeProvider.System);
        _ = services.AddSingleton(settingsStore);
        _ = services.AddSingleton(inviteGate);
        _ = services.AddSingleton<IProcessRunner, SystemProcessRunner>();
        _ = services.AddSingleton<ICodingAgent, ClaudeCodeAgent>();
        _ = services.AddSingleton<ICodingAgent, CodexAgent>();
        _ = services.AddSingleton<ICodingAgent, AntigravityAgent>();

        _ = services.AddSingleton(static sp => new PullRequestReviewDispatcher(
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetServices<ICodingAgent>(),
            sp.GetRequiredService<TimeProvider>()));

        _ = services.AddSingleton(static sp => new TunnelHost(
            sp.GetRequiredService<ReviewerSettingsStore>(),
            sp.GetRequiredService<IProcessRunner>()));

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
            sp.GetRequiredService<InviteGate>()));
    }

    /// <summary>Creates the compile-time generated <see cref="IGitHubApi"/> Refit client.</summary>
    /// <param name="serviceProvider">Root service provider.</param>
    /// <returns>Configured <see cref="IGitHubApi"/>.</returns>
    private static IGitHubApi CreateGitHubApi(IServiceProvider serviceProvider)
    {
        var store = serviceProvider.GetRequiredService<ReviewerSettingsStore>();
        var runner = serviceProvider.GetRequiredService<IProcessRunner>();
        var clock = serviceProvider.GetRequiredService<TimeProvider>();
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(PooledConnectionMinutes) };
        var (api, _) = GitHubClientHelpers.CreateClient(
            handler,
            ct => GitHubClientHelpers.ResolveTokenAsync(store.Current, runner, ct),
            clock);
        return api;
    }
}
