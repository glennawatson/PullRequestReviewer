// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Client.ViewModels;
using PullRequestReviewer.Configuration;
using ReactiveUI.Blazor;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders the local-only Owner Admin Mode interface for tunnels, invites, repository locations, OAuth and AI agent settings.</summary>
[DebuggerDisplay("AdminModeView: Section={ViewModel?.ActiveSection}")]
public partial class AdminModeView : ReactiveComponentBase<AdminModeViewModel>
{
    /// <summary>Formats <paramref name="kind"/> as a clear UI label.</summary>
    /// <param name="kind">Tunnel provider kind.</param>
    /// <returns>Human-readable provider name.</returns>
    private static string FormatProviderName(TunnelProviderKind kind) => kind switch
    {
        TunnelProviderKind.LocalOnly => "Local Loopback Only (Disabled)",
        TunnelProviderKind.External => "External / Manual Tunnel",
        TunnelProviderKind.Cloudflared => "Cloudflare Tunnel (cloudflared)",
        TunnelProviderKind.Ngrok => "Ngrok Static / OAuth Tunnel",
        TunnelProviderKind.DevTunnel => "Microsoft Dev Tunnels (devtunnel)",
        TunnelProviderKind.TailscaleServe => "Tailscale Serve (Private Tailnet)",
        TunnelProviderKind.TailscaleFunnel => "Tailscale Funnel (Public HTTPS)",
        TunnelProviderKind.Frp => "FRP Reverse Proxy (frpc)",
        TunnelProviderKind.ReverseSsh => "SSH Reverse Tunnel (ssh -R)",
        TunnelProviderKind.ManagedRelay => "Outbound WebSocket Relay",
        _ => kind.ToString(),
    };

    /// <summary>Converts blank form values into <see langword="null"/>.</summary>
    /// <param name="raw">Raw input object.</param>
    /// <returns>Trimmed value or <see langword="null"/>.</returns>
    private static string? EmptyToNull(object? raw)
    {
        var str = raw?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(str) ? null : str;
    }

    /// <summary>Reloads the Admin Mode dashboard.</summary>
    /// <returns>A task representing the refresh.</returns>
    private Task RefreshDashboardAsync() =>
        ViewModel is { } vm ? vm.LoadDashboardAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Starts sharing and mints an invitation link.</summary>
    /// <returns>A task representing the share command.</returns>
    private Task ShareServiceAsync() =>
        ViewModel is { } vm ? vm.ShareServiceAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Opens the tunnel without minting an invite.</summary>
    /// <returns>A task representing the open command.</returns>
    private Task OpenTunnelOnlyAsync() =>
        ViewModel is { } vm ? vm.OpenTunnelOnlyAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Closes the active tunnel.</summary>
    /// <returns>A task representing the close command.</returns>
    private Task CloseTunnelAsync() =>
        ViewModel is { } vm ? vm.CloseTunnelAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Triggers emergency lockdown.</summary>
    /// <returns>A task representing the lockdown command.</returns>
    private Task LockdownAsync() =>
        ViewModel is { } vm ? vm.LockdownAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Revokes an invitation.</summary>
    /// <param name="inviteId">Invitation ID.</param>
    /// <returns>A task representing the revocation.</returns>
    private Task RevokeInviteAsync(string inviteId) =>
        ViewModel is { } vm ? vm.RevokeInviteAsync(inviteId, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Persists edited settings.</summary>
    /// <returns>A task representing the save command.</returns>
    private Task SaveSettingsAsync() =>
        ViewModel is { } vm ? vm.SaveSettingsAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Updates editable tunnel options.</summary>
    /// <param name="tunnel">Updated tunnel options.</param>
    private void UpdateTunnel(TunnelOptions tunnel)
    {
        if (ViewModel is { } vm)
        {
            vm.EditableOptions = vm.EditableOptions with { Tunnel = tunnel };
        }
    }

    /// <summary>Updates editable GitHub OAuth options.</summary>
    /// <param name="oauth">Updated OAuth options.</param>
    private void UpdateOAuth(GitHubOAuthOptions oauth)
    {
        if (ViewModel is { } vm)
        {
            vm.EditableOptions = vm.EditableOptions with { GitHubOAuth = oauth };
        }
    }

    /// <summary>Updates editable AI agent profile options.</summary>
    /// <param name="agent">Updated agent options.</param>
    private void UpdateAgent(AgentProfileOptions agent)
    {
        if (ViewModel is { } vm)
        {
            vm.EditableOptions = vm.EditableOptions with { Agent = agent };
        }
    }

    /// <summary>Updates editable AI agent sandbox flags.</summary>
    /// <param name="sandbox">Updated sandbox options.</param>
    private void UpdateSandbox(AgentSandboxOptions sandbox)
    {
        if (ViewModel is { } vm)
        {
            vm.EditableOptions = vm.EditableOptions with
            {
                Agent = vm.EditableOptions.Agent with { Sandbox = sandbox },
            };
        }
    }

    /// <summary>Handles selection changes on the default tunnel provider dropdown.</summary>
    /// <param name="args">Change arguments.</param>
    private void OnDefaultTunnelChanged(ChangeEventArgs args)
    {
        if (ViewModel is { } vm && Enum.TryParse<TunnelProviderKind>(args.Value?.ToString(), out var parsed))
        {
            UpdateTunnel(vm.EditableOptions.Tunnel with { DefaultProvider = parsed });
        }
    }

    /// <summary>Handles selection changes on the guest auth policy dropdown.</summary>
    /// <param name="args">Change arguments.</param>
    private void OnGuestAuthModeChanged(ChangeEventArgs args)
    {
        if (ViewModel is { } vm && Enum.TryParse<GuestAuthMode>(args.Value?.ToString(), out var parsed))
        {
            UpdateOAuth(vm.EditableOptions.GitHubOAuth with { GuestMode = parsed });
        }
    }

    /// <summary>Handles selection changes on the Microsoft Dev Tunnel access mode dropdown.</summary>
    /// <param name="args">Change arguments.</param>
    private void OnDevTunnelAccessChanged(ChangeEventArgs args)
    {
        if (ViewModel is { } vm && Enum.TryParse<DevTunnelAccessMode>(args.Value?.ToString(), out var parsed))
        {
            UpdateTunnel(vm.EditableOptions.Tunnel with { DevTunnelAccess = parsed });
        }
    }

    /// <summary>Handles selection changes on the AI CLI agent dropdown.</summary>
    /// <param name="args">Change arguments.</param>
    private void OnAgentKindChanged(ChangeEventArgs args)
    {
        if (ViewModel is { } vm && Enum.TryParse<AgentKind>(args.Value?.ToString(), out var parsed))
        {
            UpdateAgent(vm.EditableOptions.Agent with { Kind = parsed });
        }
    }
}
