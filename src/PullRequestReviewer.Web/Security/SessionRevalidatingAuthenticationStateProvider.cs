// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Security;

/// <summary>
/// Re-checks a collaborator's session every minute while their Blazor circuit is open. Revoking the invite, or the
/// session expiring, signs the open page out instead of leaving it working until the browser reconnects.
/// </summary>
[DebuggerDisplay("SessionRevalidatingAuthenticationStateProvider")]
public sealed class SessionRevalidatingAuthenticationStateProvider : RevalidatingServerAuthenticationStateProvider
{
    /// <summary>Time between checks.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>Invite gate holding live sessions.</summary>
    private readonly InviteGate _inviteGate;

    /// <summary>Time between checks.</summary>
    private readonly TimeSpan _interval;

    /// <summary>Initializes a new instance of the <see cref="SessionRevalidatingAuthenticationStateProvider"/> class.</summary>
    /// <param name="loggerFactory">Logger factory.</param>
    /// <param name="inviteGate">Invite gate holding live sessions.</param>
    public SessionRevalidatingAuthenticationStateProvider(ILoggerFactory loggerFactory, InviteGate inviteGate)
        : this(loggerFactory, inviteGate, CheckInterval)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SessionRevalidatingAuthenticationStateProvider"/> class.</summary>
    /// <param name="loggerFactory">Logger factory.</param>
    /// <param name="inviteGate">Invite gate holding live sessions.</param>
    /// <param name="interval">Time between checks.</param>
    internal SessionRevalidatingAuthenticationStateProvider(ILoggerFactory loggerFactory, InviteGate inviteGate, TimeSpan interval)
        : base(loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(inviteGate);
        _inviteGate = inviteGate;
        _interval = interval;
    }

    /// <inheritdoc />
    protected override TimeSpan RevalidationInterval => _interval;

    /// <summary>Checks whether <paramref name="authenticationState"/> still belongs to the owner or a live collaborator session.</summary>
    /// <param name="authenticationState">Current state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the page may stay signed in.</returns>
    internal bool IsStillSignedIn(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticationState);
        cancellationToken.ThrowIfCancellationRequested();

        var user = authenticationState.User;
        var role = user.FindFirst(RequestAccessHelpers.RoleClaimType)?.Value;
        return string.Equals(role, RequestAccessHelpers.OwnerRoleValue, StringComparison.Ordinal)
            || _inviteGate.IsSessionActive(user.FindFirst(RequestAccessHelpers.SessionHashClaimType)?.Value);
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken) =>
        Task.FromResult(IsStillSignedIn(authenticationState, cancellationToken));
}
