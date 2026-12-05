// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace PullRequestReviewer.Web;

/// <summary>Configures MIME mappings, WebAssembly static file roots and SPA index fallback for the C# Blazor WebAssembly studio.</summary>
internal static class ClientStaticAssetsConfigurator
{
    /// <summary>Binary MIME type used for WebAssembly data bundles.</summary>
    private const string OctetStreamMime = "application/octet-stream";

    /// <summary>Conventional static web root directory name.</summary>
    private const string WwwRootDirectoryName = "wwwroot";

    /// <summary>Registers WebAssembly static asset middleware and non-API SPA fallback on <paramref name="app"/>.</summary>
    /// <param name="app">The Minimal API web application.</param>
    internal static void UseBlazorClientAssets(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var contentTypes = CreateContentTypeProvider();
        var roots = DiscoverAssetRoots(app);
        if (roots.Count == 0)
        {
            return;
        }

        var fileProvider = BuildFileProvider(roots);
        _ = app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
        _ = app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider, ContentTypeProvider = contentTypes, ServeUnknownFileTypes = false });

        var indexHtmlPath = FindIndexHtmlPath(roots);
        if (indexHtmlPath is not null)
        {
            _ = app.MapFallback(context =>
            {
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return Task.CompletedTask;
                }

                context.Response.ContentType = "text/html; charset=utf-8";
                return context.Response.SendFileAsync(indexHtmlPath, context.RequestAborted);
            });
        }
    }

    /// <summary>Builds a single or composite physical file provider from <paramref name="roots"/>.</summary>
    /// <param name="roots">Ordered directory roots.</param>
    /// <returns>File provider instance.</returns>
    private static IFileProvider BuildFileProvider(List<string> roots)
    {
        if (roots.Count == 1)
        {
            return new PhysicalFileProvider(roots[0]);
        }

        var providers = new IFileProvider[roots.Count];
        for (var i = 0; i < roots.Count; i++)
        {
            providers[i] = new PhysicalFileProvider(roots[i]);
        }

        return new CompositeFileProvider(providers);
    }

    /// <summary>Finds the first existing <c>index.html</c> inside <paramref name="roots"/>.</summary>
    /// <param name="roots">Ordered directory roots.</param>
    /// <returns>Full path to <c>index.html</c>, or <see langword="null"/>.</returns>
    private static string? FindIndexHtmlPath(List<string> roots)
    {
        foreach (var root in roots)
        {
            var candidate = Path.Combine(root, "index.html");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Creates a strict extension-to-MIME mapping table covering Blazor WebAssembly bundles.</summary>
    /// <returns>Configured content type provider.</returns>
    private static FileExtensionContentTypeProvider CreateContentTypeProvider()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".wasm"] = "application/wasm";
        provider.Mappings[".webcil"] = OctetStreamMime;
        provider.Mappings[".dat"] = OctetStreamMime;
        provider.Mappings[".blat"] = OctetStreamMime;
        provider.Mappings[".pdb"] = OctetStreamMime;
        provider.Mappings[".json"] = "application/json";
        provider.Mappings[".js"] = "text/javascript";
        provider.Mappings[".mjs"] = "text/javascript";
        provider.Mappings[".css"] = "text/css";
        provider.Mappings[".svg"] = "image/svg+xml";
        return provider;
    }

    /// <summary>Finds existing static asset directories across published output, explicit configuration and sibling client build folders.</summary>
    /// <param name="app">The Minimal API web application.</param>
    /// <returns>Ordered list of existing asset root directories.</returns>
    private static List<string> DiscoverAssetRoots(WebApplication app)
    {
        var candidates = new List<string>();

        var configured = app.Configuration["Reviewer:ClientWebRootPath"]
            ?? Environment.GetEnvironmentVariable("PRR_CLIENT_WWWROOT");
        AddIfExists(candidates, configured);
        AddIfExists(candidates, app.Environment.WebRootPath);
        AddIfExists(candidates, Path.Combine(AppContext.BaseDirectory, WwwRootDirectoryName));

        var siblingClientDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "PullRequestReviewer.Client"));
        if (Directory.Exists(siblingClientDir))
        {
            AddIfExists(candidates, Path.Combine(siblingClientDir, WwwRootDirectoryName));
            AddClientBinRoots(candidates, Path.Combine(siblingClientDir, "bin"));
        }

        return candidates;
    }

    /// <summary>Searches <paramref name="clientBinDir"/> for built Blazor <c>_framework</c> output directories.</summary>
    /// <param name="roots">Destination list of asset roots.</param>
    /// <param name="clientBinDir">Client <c>bin</c> directory.</param>
    private static void AddClientBinRoots(List<string> roots, string clientBinDir)
    {
        if (!Directory.Exists(clientBinDir))
        {
            return;
        }

        foreach (var wwwroot in Directory.EnumerateDirectories(clientBinDir, WwwRootDirectoryName, SearchOption.AllDirectories))
        {
            if (Directory.Exists(Path.Combine(wwwroot, "_framework")))
            {
                AddIfExists(roots, wwwroot);
            }
        }
    }

    /// <summary>Adds <paramref name="path"/> to <paramref name="roots"/> if it exists and is not already listed.</summary>
    /// <param name="roots">Destination list.</param>
    /// <param name="path">Candidate directory path.</param>
    private static void AddIfExists(List<string> roots, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full))
        {
            return;
        }

        foreach (var existing in roots)
        {
            if (string.Equals(existing, full, StringComparison.Ordinal))
            {
                return;
            }
        }

        roots.Add(full);
    }
}
