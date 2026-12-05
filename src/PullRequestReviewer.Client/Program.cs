// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using PullRequestReviewer.Client.ViewModels;
using PullRequestReviewer.Http;
using ReactiveUI.Builder;

namespace PullRequestReviewer.Client;

/// <summary>Bootstraps the Blazor WebAssembly studio application with ReactiveUI and Refit.</summary>
internal static class Program
{
    /// <summary>Application entry point.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>A task representing the running WebAssembly host.</returns>
    internal static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<App>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");

        _ = RxAppBuilder.CreateReactiveUIBuilder()
            .WithBlazorWasm()
            .BuildApp();

        _ = builder.Services.AddSingleton(_ =>
        {
            var http = new HttpClient { BaseAddress = new(builder.HostEnvironment.BaseAddress) };
            return ReviewerRefitFactory.CreateUiApi(http);
        });
        _ = builder.Services.AddSingleton<StudioViewModel>();

        await builder.Build().RunAsync().ConfigureAwait(false);
    }
}
