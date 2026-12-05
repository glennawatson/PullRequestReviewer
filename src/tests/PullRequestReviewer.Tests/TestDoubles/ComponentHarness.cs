// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Renders components with bUnit against the real app's services, as one signed-in page would see them.</summary>
[DebuggerDisplay("ComponentHarness")]
internal sealed class ComponentHarness : IAsyncDisposable
{
    /// <summary>Page scope, like one browser connection.</summary>
    private readonly AsyncServiceScope _scope;

    /// <summary>Initializes a new instance of the <see cref="ComponentHarness"/> class.</summary>
    /// <param name="app">Running app.</param>
    private ComponentHarness(WebAppHarness app)
    {
        App = app;
        _scope = app.Services.CreateAsyncScope();
        Context = new();
        Context.JSInterop.Mode = JSRuntimeMode.Loose;
        Context.Services.AddFallbackServiceProvider(_scope.ServiceProvider);
    }

    /// <summary>Gets the owner's sign-in state.</summary>
    public static Task<AuthenticationState> Owner => Task.FromResult(new AuthenticationState(RequestAccessHelpers.CreatePrincipal(RequestCaller.Owner)));

    /// <summary>Gets a collaborator's sign-in state.</summary>
    public static Task<AuthenticationState> Guest =>
        Task.FromResult(new AuthenticationState(RequestAccessHelpers.CreatePrincipal(new(IsLocalOwner: false, IsAuthenticated: true, "alice", "inv-1", "hash"))));

    /// <summary>Gets a signed-out user's state.</summary>
    public static Task<AuthenticationState> SignedOut => Task.FromResult(new AuthenticationState(new ClaimsPrincipal()));

    /// <summary>Gets the running app.</summary>
    public WebAppHarness App { get; }

    /// <summary>Gets the bUnit context.</summary>
    public BunitContext Context { get; }

    /// <summary>Gets the services of this page.</summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await _scope.DisposeAsync();
        await App.DisposeAsync();
    }

    /// <summary>Starts the app and a page scope.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The harness.</returns>
    internal static async Task<ComponentHarness> StartAsync(CancellationToken cancellationToken) =>
        new(await WebAppHarness.StartAsync(cancellationToken));

    /// <summary>Starts the app, with long-lived processes printing <paramref name="daemonLines"/>, and a bUnit context that renders against it.</summary>
    /// <param name="daemonLines">Lines a started process prints, such as a tunnel announcing its address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Started harness.</returns>
    internal static async Task<ComponentHarness> StartAsync(IReadOnlyList<string> daemonLines, CancellationToken cancellationToken) =>
        new(await WebAppHarness.StartAsync(daemonLines, cancellationToken));
}
