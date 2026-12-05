// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Client.Models;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using ReactiveUI;

namespace PullRequestReviewer.Client.ViewModels;

/// <summary>Manages Owner Admin Mode: tunnel sharing, invitations, repository/path allow-lists, OAuth tokens and AI agent settings.</summary>
[DebuggerDisplay("AdminModeViewModel: Section={ActiveSection}, Tunnel={Dashboard?.Tunnel.State}")]
public sealed class AdminModeViewModel : ReactiveObject
{
    /// <summary>Generated Refit UI API client.</summary>
    private readonly IReviewerUiApi _api;

    /// <summary>Callback notifying the shell to refresh catalog and auth state after saving settings.</summary>
    private readonly Func<CancellationToken, Task> _onSettingsApplied;

    /// <summary>Callback reporting status or error banners.</summary>
    private readonly Action<string, bool> _notifyBanner;

    /// <summary>Working editable copy of <see cref="ReviewerOptions"/>.</summary>
    private ReviewerOptions _editableOptions = new();

    /// <summary>Provider selected in the Share wizard.</summary>
    private TunnelProviderKind _shareProvider = TunnelProviderKind.Cloudflared;

    /// <summary>Guest label entered in the Share wizard.</summary>
    private string _shareGuestLabel = "external-reviewer";

    /// <summary>Optional <c>owner/repo</c> scope entered in the Share wizard.</summary>
    private string _shareScopedRepository = string.Empty;

    /// <summary>Optional external public URL entered when using manual <see cref="TunnelProviderKind.External"/>.</summary>
    private string _sharePublicBaseUrl = string.Empty;

    /// <summary>Invitation lifetime in minutes before redemption.</summary>
    private int _shareInviteMinutes = 15;

    /// <summary>Maximum redemptions allowed for a minted invite.</summary>
    private int _shareMaxUses = 1;

    /// <summary>Automatic tunnel shutoff window in minutes.</summary>
    private int _shareAutoCloseMinutes = 60;

    /// <summary>Pending organisation login input.</summary>
    private string _newOrganisationInput = string.Empty;

    /// <summary>Pending personal owner login input.</summary>
    private string _newPersonalOwnerInput = string.Empty;

    /// <summary>Pending local checkout target (<c>owner</c> or <c>owner/repo</c>) input.</summary>
    private string _newMappingTarget = string.Empty;

    /// <summary>Pending local disk directory path input.</summary>
    private string _newMappingLocalPath = string.Empty;

    /// <summary>Comma-separated Cloudflare Quick Tunnel allowed email addresses.</summary>
    private string _cloudflareAllowedEmailsText = string.Empty;

    /// <summary>Comma-separated GitHub logins permitted when using GitHub OAuth guest sign-in.</summary>
    private string _oauthAllowedLoginsText = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="AdminModeViewModel"/> class.</summary>
    /// <param name="api">Typed Refit UI API client.</param>
    /// <param name="onSettingsApplied">Callback invoked after host settings are saved.</param>
    /// <param name="notifyBanner">Status banner callback.</param>
    public AdminModeViewModel(
        IReviewerUiApi api,
        Func<CancellationToken, Task> onSettingsApplied,
        Action<string, bool> notifyBanner)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(onSettingsApplied);
        ArgumentNullException.ThrowIfNull(notifyBanner);

        _api = api;
        _onSettingsApplied = onSettingsApplied;
        _notifyBanner = notifyBanner;
    }

    /// <summary>Gets or sets the active Admin Mode section tab.</summary>
    public AdminSectionTab ActiveSection
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the loaded administrative dashboard state.</summary>
    public AdminDashboardResponse? Dashboard
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets or sets the editable reviewer configuration.</summary>
    public ReviewerOptions EditableOptions
    {
        get => _editableOptions;
        set => _ = this.RaiseAndSetIfChanged(ref _editableOptions, value);
    }

    /// <summary>Gets or sets the tunnel provider selected for sharing.</summary>
    public TunnelProviderKind ShareProvider
    {
        get => _shareProvider;
        set => _ = this.RaiseAndSetIfChanged(ref _shareProvider, value);
    }

    /// <summary>Gets or sets the display label assigned to a newly minted invitation.</summary>
    public string ShareGuestLabel
    {
        get => _shareGuestLabel;
        set => _ = this.RaiseAndSetIfChanged(ref _shareGuestLabel, value);
    }

    /// <summary>Gets or sets the optional <c>owner/repo</c> scope restriction for the invitation.</summary>
    public string ShareScopedRepository
    {
        get => _shareScopedRepository;
        set => _ = this.RaiseAndSetIfChanged(ref _shareScopedRepository, value);
    }

    /// <summary>Gets or sets the public base URL when sharing via <see cref="TunnelProviderKind.External"/>.</summary>
    public string SharePublicBaseUrl
    {
        get => _sharePublicBaseUrl;
        set => _ = this.RaiseAndSetIfChanged(ref _sharePublicBaseUrl, value);
    }

    /// <summary>Gets or sets the invitation expiry in minutes.</summary>
    public int ShareInviteMinutes
    {
        get => _shareInviteMinutes;
        set => _ = this.RaiseAndSetIfChanged(ref _shareInviteMinutes, value);
    }

    /// <summary>Gets or sets the maximum redemptions allowed for a minted invitation.</summary>
    public int ShareMaxUses
    {
        get => _shareMaxUses;
        set => _ = this.RaiseAndSetIfChanged(ref _shareMaxUses, value);
    }

    /// <summary>Gets or sets the automatic tunnel close window in minutes.</summary>
    public int ShareAutoCloseMinutes
    {
        get => _shareAutoCloseMinutes;
        set => _ = this.RaiseAndSetIfChanged(ref _shareAutoCloseMinutes, value);
    }

    /// <summary>Gets the most recently generated share link and one-time raw invite secret.</summary>
    public ShareTunnelResponse? LatestShareResult
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets or sets the pending GitHub organisation login to add.</summary>
    public string NewOrganisationInput
    {
        get => _newOrganisationInput;
        set => _ = this.RaiseAndSetIfChanged(ref _newOrganisationInput, value);
    }

    /// <summary>Gets or sets the pending personal GitHub account login to add.</summary>
    public string NewPersonalOwnerInput
    {
        get => _newPersonalOwnerInput;
        set => _ = this.RaiseAndSetIfChanged(ref _newPersonalOwnerInput, value);
    }

    /// <summary>Gets or sets the pending local mapping target (<c>owner</c> or <c>owner/repo</c>).</summary>
    public string NewMappingTarget
    {
        get => _newMappingTarget;
        set => _ = this.RaiseAndSetIfChanged(ref _newMappingTarget, value);
    }

    /// <summary>Gets or sets the pending local filesystem directory path.</summary>
    public string NewMappingLocalPath
    {
        get => _newMappingLocalPath;
        set => _ = this.RaiseAndSetIfChanged(ref _newMappingLocalPath, value);
    }

    /// <summary>Gets or sets comma-separated Cloudflare Quick Tunnel allowed email addresses.</summary>
    public string CloudflareAllowedEmailsText
    {
        get => _cloudflareAllowedEmailsText;
        set => _ = this.RaiseAndSetIfChanged(ref _cloudflareAllowedEmailsText, value);
    }

    /// <summary>Gets or sets comma-separated GitHub logins permitted for GitHub OAuth guest sign-in.</summary>
    public string OAuthAllowedLoginsText
    {
        get => _oauthAllowedLoginsText;
        set => _ = this.RaiseAndSetIfChanged(ref _oauthAllowedLoginsText, value);
    }

    /// <summary>Gets a value indicating whether an administrative request is executing.</summary>
    public bool IsBusy
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Loads the current administrative dashboard and synchronizes editable form fields.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous load.</returns>
    public async Task LoadDashboardAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var data = await _api.GetAdminDashboardAsync(cancellationToken).ConfigureAwait(false);
            Dashboard = data;
            HydrateEditableOptions(data.Options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Could not load Admin Mode: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Adds <see cref="NewOrganisationInput"/> to the editable allowed organisations list.</summary>
    public void AddOrganisation()
    {
        var trimmed = _newOrganisationInput.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        if (!ContainsIgnoreCase(_editableOptions.AllowedOrganisations, trimmed))
        {
            EditableOptions = _editableOptions with
            {
                AllowedOrganisations = [.. _editableOptions.AllowedOrganisations, trimmed],
            };
        }

        NewOrganisationInput = string.Empty;
    }

    /// <summary>Removes <paramref name="org"/> from the editable allowed organisations list.</summary>
    /// <param name="org">Organisation login to remove.</param>
    public void RemoveOrganisation(string org) =>
        EditableOptions = _editableOptions with
        {
            AllowedOrganisations = CopyWithoutIgnoreCase(_editableOptions.AllowedOrganisations, org),
        };

    /// <summary>Adds <see cref="NewPersonalOwnerInput"/> to the editable allowed personal owners list.</summary>
    public void AddPersonalOwner()
    {
        var trimmed = _newPersonalOwnerInput.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        if (!ContainsIgnoreCase(_editableOptions.AllowedPersonalOwners, trimmed))
        {
            EditableOptions = _editableOptions with
            {
                AllowedPersonalOwners = [.. _editableOptions.AllowedPersonalOwners, trimmed],
            };
        }

        NewPersonalOwnerInput = string.Empty;
    }

    /// <summary>Removes <paramref name="owner"/> from the editable allowed personal owners list.</summary>
    /// <param name="owner">Personal GitHub login to remove.</param>
    public void RemovePersonalOwner(string owner) =>
        EditableOptions = _editableOptions with
        {
            AllowedPersonalOwners = CopyWithoutIgnoreCase(_editableOptions.AllowedPersonalOwners, owner),
        };

    /// <summary>Adds a new local disk repository mapping from <see cref="NewMappingTarget"/> and <see cref="NewMappingLocalPath"/>.</summary>
    public void AddLocalMapping()
    {
        var target = _newMappingTarget.Trim();
        var path = _newMappingLocalPath.Trim();
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var updated = CopyMappingsWithoutTarget(_editableOptions.LocalRepositoryLocations, target);
        updated.Add(new(target, path));

        EditableOptions = _editableOptions with { LocalRepositoryLocations = updated };
        NewMappingTarget = string.Empty;
        NewMappingLocalPath = string.Empty;
    }

    /// <summary>Removes a local disk repository mapping by target.</summary>
    /// <param name="target">Mapping target key (<c>owner</c> or <c>owner/repo</c>).</param>
    public void RemoveLocalMapping(string target) =>
        EditableOptions = _editableOptions with
        {
            LocalRepositoryLocations = CopyMappingsWithoutTarget(_editableOptions.LocalRepositoryLocations, target),
        };

    /// <summary>Persists and hot-reloads <see cref="EditableOptions"/> on the host.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous save.</returns>
    public async Task SaveSettingsAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var toSave = _editableOptions with
            {
                Tunnel = _editableOptions.Tunnel with { AllowedEmails = SplitCsv(_cloudflareAllowedEmailsText) },
                GitHubOAuth = _editableOptions.GitHubOAuth with { AllowedGitHubLogins = SplitCsv(_oauthAllowedLoginsText) },
            };

            var saved = await _api.SaveAdminSettingsAsync(toSave, cancellationToken).ConfigureAwait(false);
            HydrateEditableOptions(saved);
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            await _onSettingsApplied(cancellationToken).ConfigureAwait(false);
            _notifyBanner("Saved and hot-reloaded owner settings.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Failed to save settings: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Opens the selected tunnel provider on the guest port and mints an expiring fragment invitation.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task representing the asynchronous share command.</returns>
    public async Task ShareServiceAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var req = BuildShareRequest();
            LatestShareResult = await _api.ShareServiceAsync(req, cancellationToken).ConfigureAwait(false);
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner("Started guest sharing and minted one-time invitation link.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Share service failed: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Opens the selected tunnel provider without minting a new invitation.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task representing the asynchronous tunnel start.</returns>
    public async Task OpenTunnelOnlyAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            _ = await _api.OpenTunnelAsync(BuildShareRequest(), cancellationToken).ConfigureAwait(false);
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Opened {_shareProvider} tunnel targeting guest loopback port.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Could not open tunnel: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Closes the active tunnel while leaving existing invitations intact.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task representing the asynchronous close.</returns>
    public async Task CloseTunnelAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            _ = await _api.CloseTunnelAsync(cancellationToken).ConfigureAwait(false);
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner("Closed active guest tunnel.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Failed to close tunnel: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Executes emergency lockdown: terminates any tunnel and revokes all invites and sessions.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task representing the asynchronous lockdown.</returns>
    public async Task LockdownAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            _ = await _api.LockdownAsync(cancellationToken).ConfigureAwait(false);
            LatestShareResult = null;
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            await _onSettingsApplied(cancellationToken).ConfigureAwait(false);
            _notifyBanner("Emergency lockdown applied: tunnel stopped and all guest credentials revoked.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Lockdown failed: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Revokes a single guest invitation and any sessions redeemed from it.</summary>
    /// <param name="inviteId">Invitation identifier.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous revocation.</returns>
    public async Task RevokeInviteAsync(string inviteId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);
        try
        {
            await _api.RevokeInviteAsync(inviteId, cancellationToken).ConfigureAwait(false);
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
            _notifyBanner($"Revoked invitation {inviteId}.", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifyBanner($"Could not revoke invitation: {ex.Message}", true);
        }
    }

    /// <summary>Checks case-insensitively whether <paramref name="items"/> contains <paramref name="candidate"/>.</summary>
    /// <param name="items">Source list.</param>
    /// <param name="candidate">Value to locate.</param>
    /// <returns><see langword="true"/> if found; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsIgnoreCase(IReadOnlyList<string> items, string candidate)
    {
        foreach (var item in items)
        {
            if (string.Equals(item, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies <paramref name="items"/> omitting entries matching <paramref name="removed"/> case-insensitively.</summary>
    /// <param name="items">Source list.</param>
    /// <param name="removed">Value to omit.</param>
    /// <returns>Filtered list.</returns>
    private static List<string> CopyWithoutIgnoreCase(IReadOnlyList<string> items, string removed)
    {
        var copy = new List<string>(items.Count);
        foreach (var item in items)
        {
            if (!string.Equals(item, removed, StringComparison.OrdinalIgnoreCase))
            {
                copy.Add(item);
            }
        }

        return copy;
    }

    /// <summary>Copies <paramref name="items"/> omitting mappings whose target matches <paramref name="target"/>.</summary>
    /// <param name="items">Source mappings.</param>
    /// <param name="target">Target key to omit.</param>
    /// <returns>Filtered mapping list.</returns>
    private static List<LocalRepositoryMapping> CopyMappingsWithoutTarget(
        IReadOnlyList<LocalRepositoryMapping> items,
        string target)
    {
        var copy = new List<LocalRepositoryMapping>(items.Count);
        foreach (var item in items)
        {
            if (!string.Equals(item.Target, target, StringComparison.OrdinalIgnoreCase))
            {
                copy.Add(item);
            }
        }

        return copy;
    }

    /// <summary>Splits comma- or semicolon-delimited text into trimmed entries.</summary>
    /// <param name="raw">Raw delimited text.</param>
    /// <returns>Trimmed non-empty values.</returns>
    private static List<string> SplitCsv(string raw) =>
        [.. raw.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>Populates editable form fields from loaded <see cref="ReviewerOptions"/>.</summary>
    /// <param name="options">Loaded reviewer options.</param>
    private void HydrateEditableOptions(ReviewerOptions options)
    {
        EditableOptions = options;
        ShareProvider = options.Tunnel.DefaultProvider;
        SharePublicBaseUrl = options.Tunnel.ConfiguredPublicUrl ?? string.Empty;
        ShareInviteMinutes = options.Tunnel.DefaultInviteExpiryMinutes;
        ShareAutoCloseMinutes = options.Tunnel.AutoCloseMinutes;
        CloudflareAllowedEmailsText = string.Join(", ", options.Tunnel.AllowedEmails);
        OAuthAllowedLoginsText = string.Join(", ", options.GitHubOAuth.AllowedGitHubLogins);
    }

    /// <summary>Constructs a <see cref="ShareTunnelRequest"/> from current wizard inputs.</summary>
    /// <returns>The share request payload.</returns>
    private ShareTunnelRequest BuildShareRequest() =>
        new(
            _shareProvider,
            _shareAutoCloseMinutes,
            string.IsNullOrWhiteSpace(_sharePublicBaseUrl) ? null : _sharePublicBaseUrl.Trim(),
            string.IsNullOrWhiteSpace(_shareGuestLabel) ? "invited-reviewer" : _shareGuestLabel.Trim(),
            _shareInviteMinutes,
            _shareMaxUses,
            string.IsNullOrWhiteSpace(_shareScopedRepository) ? null : _shareScopedRepository.Trim());
}
