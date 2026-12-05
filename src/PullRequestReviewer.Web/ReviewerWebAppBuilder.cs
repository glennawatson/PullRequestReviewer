// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Dependencies;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web;

/// <summary>Configures the Native AOT Minimal API pipeline, security headers, dual-port loopback binding and services.</summary>
internal static class ReviewerWebAppBuilder
{
    /// <summary>Maximum valid TCP port number.</summary>
    private const int MaxTcpPort = 65_535;

    /// <summary>Content-Security-Policy header enforced on every HTML and API response.</summary>
    private const string StrictCspHeader =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'";

    /// <summary>Creates and configures the <see cref="WebApplication"/>.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="configureOverrides">Optional builder override callback used by integration tests.</param>
    /// <returns>The configured <see cref="WebApplication"/>.</returns>
    internal static WebApplication BuildApplication(
        string[] args,
        Action<WebApplicationBuilder>? configureOverrides)
    {
        var builder = WebApplication.CreateSlimBuilder(args);

        var seedOptions = LoadInitialOptionsFromConfig(builder.Configuration);
        var settingsFile = builder.Configuration["Reviewer:SettingsFilePath"];
        var settingsStore = new ReviewerSettingsStore(seedOptions, settingsFile);

        ConfigureLoopbackBindings(builder, settingsStore.CurrentOptions);

        _ = builder.Services.ConfigureHttpJsonOptions(static json =>
            json.SerializerOptions.TypeInfoResolverChain.Insert(0, WebApiJsonContext.Default));

        RegisterReviewerServices(builder.Services, settingsStore);
        configureOverrides?.Invoke(builder);

        var app = builder.Build();
        app.Services.GetRequiredService<RepositoryCatalog>().UpdateConfiguration(
            settingsStore.CurrentOptions,
            settingsStore.CurrentPolicy);

        UseHardeningHeaders(app);
        ClientStaticAssetsConfigurator.UseBlazorClientAssets(app);

        ReviewerEndpoints.MapReviewerEndpoints(app);
        return app;
    }

    /// <summary>Configures Kestrel to bind strictly to <c>127.0.0.1</c> on both OwnerPort and GuestPort unless overridden.</summary>
    /// <param name="builder">Web application builder.</param>
    /// <param name="options">Active reviewer options.</param>
    private static void ConfigureLoopbackBindings(WebApplicationBuilder builder, ReviewerOptions options)
    {
        var explicitUrls = builder.Configuration["URLS"] ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(explicitUrls))
        {
            return;
        }

        _ = builder.WebHost.ConfigureKestrel((_, kestrel) =>
        {
            kestrel.Listen(IPAddress.Loopback, options.OwnerPort);
            if (options.GuestPort != options.OwnerPort && options.GuestPort > 0)
            {
                kestrel.Listen(IPAddress.Loopback, options.GuestPort);
            }
        });
    }

    /// <summary>Registers library and web services into dependency injection without runtime reflection.</summary>
    /// <param name="services">DI service collection.</param>
    /// <param name="settingsStore">Settings store singleton.</param>
    private static void RegisterReviewerServices(IServiceCollection services, ReviewerSettingsStore settingsStore)
    {
        _ = services.AddSingleton(TimeProvider.System);
        _ = services.AddSingleton(settingsStore);
        _ = services.AddSingleton(static sp => sp.GetRequiredService<ReviewerSettingsStore>().CurrentOptions);
        _ = services.AddSingleton(static sp => sp.GetRequiredService<ReviewerSettingsStore>().CurrentPolicy);
        _ = services.AddSingleton<ICommandRunner>(static _ => new ProcessCommandRunner());
        _ = services.AddSingleton(static sp => new SecurityAuditLog(sp.GetRequiredService<TimeProvider>()));
        _ = services.AddSingleton(static sp =>
            new InviteTokenService(
                sp.GetRequiredService<TimeProvider>(),
                Environment.GetEnvironmentVariable("PRR_OWNER_TOKEN")));

        _ = services.AddSingleton(static sp =>
            new GitHubCliService(
                sp.GetRequiredService<ReviewerOptions>(),
                sp.GetRequiredService<ICommandRunner>(),
                sp.GetRequiredService<TimeProvider>()));
        _ = services.AddGitHubRefitClients(static (sp, _, ct) =>
            sp.GetRequiredService<GitHubCliService>().GetTokenAsync(ct));

        _ = services.AddSingleton(static sp =>
            new GitHubOAuthService(
                sp.GetRequiredService<ReviewerSettingsStore>().CurrentOptions.GitHubOAuth,
                sp.GetRequiredService<IGitHubOAuthApi>(),
                sp.GetRequiredService<IGitHubViewerApi>(),
                sp.GetRequiredService<TimeProvider>()));

        _ = services.AddSingleton(static sp => new ScratchWorkspaceManager(sp.GetRequiredService<ReviewerOptions>()));
        _ = services.AddSingleton<IAgentReviewRunner>(static sp =>
            new CliAgentReviewRunner(
                sp.GetRequiredService<ReviewerOptions>(),
                sp.GetRequiredService<ICommandRunner>(),
                sp.GetRequiredService<ScratchWorkspaceManager>(),
                sp.GetRequiredService<GitHubCliService>()));
        _ = services.AddSingleton(static sp =>
            new RepositoryCatalog(
                sp.GetRequiredService<IGitHubApi>(),
                sp.GetRequiredService<AllowedSourcePolicy>(),
                sp.GetRequiredService<TimeProvider>()));
        _ = services.AddSingleton(static sp =>
            new ReviewCoordinator(
                sp.GetRequiredService<ReviewerOptions>(),
                sp.GetRequiredService<IGitHubApi>(),
                sp.GetRequiredService<ScratchWorkspaceManager>(),
                sp.GetRequiredService<IAgentReviewRunner>(),
                sp.GetRequiredService<GitHubCliService>(),
                sp.GetRequiredService<SecurityAuditLog>(),
                sp.GetRequiredService<TimeProvider>()));
        _ = services.AddSingleton(static sp =>
            new TunnelManager(
                sp.GetRequiredService<ReviewerSettingsStore>().CurrentOptions.Tunnel,
                sp.GetRequiredService<ICommandRunner>(),
                sp.GetRequiredService<InviteTokenService>(),
                sp.GetRequiredService<SecurityAuditLog>()));
        _ = services.AddSingleton(static sp =>
            new WebRequestAuthenticator(
                sp.GetRequiredService<ReviewerSettingsStore>(),
                sp.GetRequiredService<InviteTokenService>()));
    }

    /// <summary>Attaches strict CSP, clickjacking and MIME-sniffing headers on every HTTP response.</summary>
    /// <param name="app">Web application.</param>
    private static void UseHardeningHeaders(WebApplication app) =>
        _ = app.Use(static (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["Content-Security-Policy"] = StrictCspHeader;
            headers["X-Frame-Options"] = "DENY";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });

    /// <summary>Reads bootstrap configuration values explicitly without reflection-based <c>ConfigurationBinder</c>.</summary>
    /// <param name="configuration">Bootstrap configuration manager.</param>
    /// <returns>Seeded reviewer options.</returns>
    private static ReviewerOptions LoadInitialOptionsFromConfig(ConfigurationManager configuration)
    {
        var orgs = ReadStringSection(configuration.GetSection("Reviewer:AllowedOrganisations"));
        var personal = ReadStringSection(configuration.GetSection("Reviewer:AllowedPersonalOwners"));
        var mappings = ReadMappingsSection(configuration.GetSection("Reviewer:LocalRepositoryLocations"));

        var ownerPort = ParsePort(configuration["Reviewer:OwnerPort"], ReviewerOptions.DefaultOwnerPort);
        var guestPort = ParsePort(configuration["Reviewer:GuestPort"], ReviewerOptions.DefaultGuestPort);
        var agentKind = Enum.TryParse<AgentKind>(configuration["Reviewer:Agent:Kind"], ignoreCase: true, out var parsedKind)
            ? parsedKind
            : AgentKind.ClaudeCode;

        var defaultTunnel = Enum.TryParse<TunnelProviderKind>(configuration["Reviewer:Tunnel:DefaultProvider"], ignoreCase: true, out var parsedTunnel)
            ? parsedTunnel
            : TunnelProviderKind.External;

        return new()
        {
            AllowedOrganisations = orgs,
            AllowedPersonalOwners = personal,
            LocalRepositoryLocations = mappings,
            OwnerPort = ownerPort,
            GuestPort = guestPort,
            ScratchRootDirectory = configuration["Reviewer:ScratchRootDirectory"],
            Agent = new() { Kind = agentKind, Model = configuration["Reviewer:Agent:Model"] },
            Tunnel = new() { DefaultProvider = defaultTunnel, ConfiguredPublicUrl = configuration["Reviewer:Tunnel:ConfiguredPublicUrl"], NgrokDomain = configuration["Reviewer:Tunnel:NgrokDomain"] },
        };
    }

    /// <summary>Reads a configuration array of strings without reflection.</summary>
    /// <param name="section">Configuration section.</param>
    /// <returns>Trimmed string list.</returns>
    private static List<string> ReadStringSection(IConfigurationSection section)
    {
        var items = new List<string>();
        foreach (var child in section.GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
            {
                items.Add(child.Value.Trim());
            }
        }

        return items;
    }

    /// <summary>Reads local checkout folder mappings from configuration without reflection.</summary>
    /// <param name="section">Configuration section.</param>
    /// <returns>Parsed local repository mappings.</returns>
    private static List<LocalRepositoryMapping> ReadMappingsSection(IConfigurationSection section)
    {
        var mappings = new List<LocalRepositoryMapping>();
        foreach (var child in section.GetChildren())
        {
            var target = child["Target"];
            var localPath = child["LocalPath"];
            if (!string.IsNullOrWhiteSpace(target) && !string.IsNullOrWhiteSpace(localPath))
            {
                mappings.Add(new(target.Trim(), localPath.Trim()));
            }
        }

        return mappings;
    }

    /// <summary>Parses a TCP port setting or returns <paramref name="fallback"/>.</summary>
    /// <param name="portText">Raw port string.</param>
    /// <param name="fallback">Default port number.</param>
    /// <returns>Validated TCP port.</returns>
    private static int ParsePort(string? portText, int fallback) =>
        int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
        && parsed is > 0 and <= MaxTcpPort
            ? parsed
            : fallback;
}
