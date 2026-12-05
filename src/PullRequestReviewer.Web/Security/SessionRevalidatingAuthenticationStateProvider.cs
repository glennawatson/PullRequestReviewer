// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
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

    /// <summary>Initializes a new instance of the <see cref="SessionRevalidatingAuthenticationStateProvider"/> class.</summary>
    /// <param name="loggerFactory">Logger factory.</param>
    /// <param name="inviteGate">Invite gate holding live sessions.</param>
    public SessionRevalidatingAuthenticationStateProvider(ILoggerFactory loggerFactory, InviteGate inviteGate)
        : base(loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(inviteGate);
        _inviteGate = inviteGate;
    }

    /// <inheritdoc />
    protected override TimeSpan RevalidationInterval => CheckInterval;

    /// <inheritdoc />
    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticationState);
        cancellationToken.ThrowIfCancellationRequested();

        var user = authenticationState.User;
        var role = user.FindFirst(RequestAccessHelpers.RoleClaimType)?.Value;
        if (string.Equals(role, RequestAccessHelpers.OwnerRoleValue, StringComparison.Ordinal))
        {
            return Task.FromResult(true);
        }

        var sessionHash = user.FindFirst(RequestAccessHelpers.SessionHashClaimType)?.Value;
        return Task.FromResult(_inviteGate.IsSessionActive(sessionHash));
    }
}
