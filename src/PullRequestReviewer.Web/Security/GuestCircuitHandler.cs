// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Security;

/// <summary>Applies <see cref="GuestCircuitLimiter"/> when a collaborator opens, signs out of, or closes a page.</summary>
[DebuggerDisplay("GuestCircuitHandler: Invite={_inviteId}")]
public sealed class GuestCircuitHandler : CircuitHandler, IDisposable
{
    /// <summary>Shared per-invite counter.</summary>
    private readonly GuestCircuitLimiter _limiter;

    /// <summary>Authentication state of this circuit.</summary>
    private readonly AuthenticationStateProvider _authenticationStateProvider;

    /// <summary>Security audit log.</summary>
    private readonly SecurityAuditLog _auditLog;

    /// <summary>Invite holding a slot for this circuit.</summary>
    private string? _inviteId;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="GuestCircuitHandler"/> class.</summary>
    /// <param name="limiter">Shared per-invite counter.</param>
    /// <param name="authenticationStateProvider">Authentication state of this circuit.</param>
    /// <param name="auditLog">Security audit log.</param>
    public GuestCircuitHandler(GuestCircuitLimiter limiter, AuthenticationStateProvider authenticationStateProvider, SecurityAuditLog auditLog)
    {
        ArgumentNullException.ThrowIfNull(limiter);
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);
        ArgumentNullException.ThrowIfNull(auditLog);
        _limiter = limiter;
        _authenticationStateProvider = authenticationStateProvider;
        _auditLog = auditLog;
        _authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Thrown, closing the circuit, when the invite already has too many open pages.</exception>
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await _authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        var inviteId = state.User.FindFirst(RequestAccessHelpers.InviteIdClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(inviteId))
        {
            return;
        }

        if (!_limiter.TryEnter(inviteId))
        {
            RecordLimitReached(inviteId, state.User);
            throw new InvalidOperationException("Too many open pages for this invite. Close another tab and reload.");
        }

        Volatile.Write(ref _inviteId, inviteId);
    }

    /// <inheritdoc />
    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        ReleaseSlot();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationStateChanged;
        ReleaseSlot();
    }

    /// <summary>Starts watching the new authentication state.</summary>
    /// <param name="task">New authentication state.</param>
    private void OnAuthenticationStateChanged(Task<AuthenticationState> task) => _ = ReleaseWhenSignedOutAsync(task);

    /// <summary>Releases the slot once the session has been revoked or has expired.</summary>
    /// <param name="task">New authentication state.</param>
    /// <returns>A task that completes when the state is known.</returns>
    private async Task ReleaseWhenSignedOutAsync(Task<AuthenticationState> task)
    {
        try
        {
            var state = await task.ConfigureAwait(false);
            if (state.User.Identity is not { IsAuthenticated: true })
            {
                ReleaseSlot();
            }
        }
        catch (OperationCanceledException)
        {
            // The circuit is closing; OnCircuitClosedAsync releases the slot.
        }
    }

    /// <summary>Returns this circuit's slot to the limiter, once.</summary>
    private void ReleaseSlot()
    {
        if (Interlocked.Exchange(ref _inviteId, null) is { } inviteId)
        {
            _limiter.Exit(inviteId);
        }
    }

    /// <summary>Records a page refused because its invite has too many open.</summary>
    /// <param name="inviteId">Invite ID.</param>
    /// <param name="user">Signed-in collaborator.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RecordLimitReached(string inviteId, ClaimsPrincipal user) =>
        _auditLog.Record(
            "access",
            "circuit.limit",
            AuditOutcomes.Denied,
            $"invite:{inviteId} ({user.FindFirst(ClaimTypes.Name)?.Value})",
            source: null,
            target: null,
            $"More than {GuestCircuitLimiter.Limit} open pages.");
}
