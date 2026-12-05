// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Client.Models;
using PullRequestReviewer.Client.Services;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using ReactiveUI;

namespace PullRequestReviewer.Client.ViewModels;

/// <summary>Root ReactiveUI view model coordinating studio authentication, URL fragment redemption, theme and workspace tabs.</summary>
[DebuggerDisplay("StudioViewModel: Role={AuthStatus?.Role}, Tab={ActiveTab}")]
public sealed class StudioViewModel : ReactiveObject, IDisposable
{
    /// <summary>Generated Refit UI API client.</summary>
    private readonly IReviewerUiApi _api;

    /// <summary>Manual owner token input on the local auth gate.</summary>
    private string _ownerTokenInput = string.Empty;

    /// <summary>Manual guest invite token input on the auth gate.</summary>
    private string _guestInviteInput = string.Empty;

    /// <summary>Invite token held in memory when the host requires combined Invite + GitHub OAuth sign-in.</summary>
    private string? _pendingOAuthInviteToken;

    /// <summary>Initializes a new instance of the <see cref="StudioViewModel"/> class.</summary>
    /// <param name="api">Typed Refit UI API client.</param>
    public StudioViewModel(IReviewerUiApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        _api = api;
        Reviews = new(api, SetBanner);
        Admin = new(api, RefreshAuthenticatedStateAsync, SetBanner);
    }

    /// <summary>Gets the child review workspace view model.</summary>
    public ReviewWorkspaceViewModel Reviews { get; }

    /// <summary>Gets the child Owner Admin Mode view model.</summary>
    public AdminModeViewModel Admin { get; }

    /// <summary>Gets or sets the active top-level studio tab.</summary>
    public StudioTab ActiveTab
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the current caller authentication status.</summary>
    public AuthStatusResponse? AuthStatus
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets the loaded agentic API discovery manifest.</summary>
    public ServiceDiscoveryDocument? Manifest
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets or sets a value indicating whether the studio uses the obsidian dark theme.</summary>
    public bool IsDarkTheme
    {
        get => field;
        set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = true;

    /// <summary>Gets or sets the owner bootstrap token entered on the local unlock card.</summary>
    public string OwnerTokenInput
    {
        get => _ownerTokenInput;
        set => _ = this.RaiseAndSetIfChanged(ref _ownerTokenInput, value);
    }

    /// <summary>Gets or sets the guest invitation token entered on the auth gate.</summary>
    public string GuestInviteInput
    {
        get => _guestInviteInput;
        set => _ = this.RaiseAndSetIfChanged(ref _guestInviteInput, value);
    }

    /// <summary>Gets any invitation token awaiting combined GitHub OAuth sign-in.</summary>
    public string? PendingOAuthInviteToken
    {
        get => _pendingOAuthInviteToken;
        private set => _ = this.RaiseAndSetIfChanged(ref _pendingOAuthInviteToken, value);
    }

    /// <summary>Gets the current status banner text, if any.</summary>
    public string? StatusBanner
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets a value indicating whether <see cref="StatusBanner"/> describes an error.</summary>
    public bool IsErrorBanner
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>Gets a value indicating whether initial authentication bootstrap is running.</summary>
    public bool IsInitializing
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = true;

    /// <summary>Gets the resolved origin base URL for API snippet rendering.</summary>
    public string HostBaseUrl
    {
        get => field;
        private set => _ = this.RaiseAndSetIfChanged(ref field, value);
    } = "http://127.0.0.1:5179";

    /// <summary>Gets a value indicating whether the signed-in caller has Owner privileges.</summary>
    public bool IsOwner => AuthStatus?.Role == CallerRoleKind.Owner;

    /// <summary>Gets a value indicating whether the caller is signed in as either Owner or Guest.</summary>
    public bool IsAuthenticated => AuthStatus is { Role: CallerRoleKind.Owner or CallerRoleKind.Guest };

    /// <summary>Gets the relative GitHub OAuth login URL, incorporating any paired invitation token.</summary>
    public string GitHubOAuthLoginUrl =>
        string.IsNullOrWhiteSpace(_pendingOAuthInviteToken)
            ? "/api/auth/github/login"
            : $"/api/auth/github/login?invite={Uri.EscapeDataString(_pendingOAuthInviteToken)}";

    /// <summary>Bootstraps authentication state and exchanges any <c>#owner=</c> or <c>#invite=</c> URL fragment.</summary>
    /// <param name="currentUri">Full browser URI.</param>
    /// <param name="replaceUrl">Callback scrubbing sensitive fragments from browser history.</param>
    /// <param name="cancellationToken">Cancels the bootstrap HTTP calls.</param>
    /// <returns>A task representing the asynchronous initialization.</returns>
    public async Task InitializeAsync(
        string currentUri,
        Action<string>? replaceUrl,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentUri);
        IsInitializing = true;

        try
        {
            if (Uri.TryCreate(currentUri, UriKind.Absolute, out var parsedOrigin))
            {
                HostBaseUrl = parsedOrigin.GetLeftPart(UriPartial.Authority);
            }

            var extracted = FragmentCredentialExtractor.Extract(currentUri);
            if (extracted.OwnerToken is not null || extracted.InviteToken is not null)
            {
                replaceUrl?.Invoke(extracted.CleanedUri);
            }

            var status = await _api.GetAuthStatusAsync(cancellationToken).ConfigureAwait(false);
            AuthStatus = status;

            if (extracted.OwnerToken is { } ownerSecret && status.IsDirectLocalConnection)
            {
                await ExchangeOwnerTokenInternalAsync(ownerSecret, cancellationToken).ConfigureAwait(false);
            }
            else if (extracted.InviteToken is { } inviteSecret)
            {
                await HandleFragmentInviteAsync(inviteSecret, status, cancellationToken).ConfigureAwait(false);
            }

            await RefreshAuthenticatedStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetBanner($"Failed to connect to PullRequestReviewer host: {ex.Message}", isError: true);
        }
        finally
        {
            IsInitializing = false;
        }
    }

    /// <summary>Switches to <paramref name="tab"/>, loading Admin or Agentic data when needed.</summary>
    /// <param name="tab">Target studio tab.</param>
    /// <param name="cancellationToken">Cancels any lazy load call.</param>
    /// <returns>A task representing the tab switch.</returns>
    public async Task SelectTabAsync(StudioTab tab, CancellationToken cancellationToken)
    {
        ActiveTab = tab;
        if (tab == StudioTab.AdminMode && IsOwner)
        {
            await Admin.LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (tab == StudioTab.AgenticApi && IsAuthenticated && Manifest is null)
        {
            Manifest = await _api.GetAgentManifestAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Signs in as the local PC owner using <see cref="OwnerTokenInput"/>.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous sign-in.</returns>
    public async Task SignInOwnerAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_ownerTokenInput))
        {
            SetBanner("Enter the local owner bootstrap token printed in the server console.", isError: true);
            return;
        }

        try
        {
            await ExchangeOwnerTokenInternalAsync(_ownerTokenInput.Trim(), cancellationToken).ConfigureAwait(false);
            OwnerTokenInput = string.Empty;
            await RefreshAuthenticatedStateAsync(cancellationToken).ConfigureAwait(false);
            SetBanner("Unlocked local Owner session.", isError: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetBanner($"Owner unlock rejected: {ex.Message}", isError: true);
        }
    }

    /// <summary>Redeems <see cref="GuestInviteInput"/> into a guest session cookie.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous redemption.</returns>
    public async Task RedeemGuestInviteAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_guestInviteInput))
        {
            SetBanner("Paste your single-use prr_... invitation token.", isError: true);
            return;
        }

        var trimmed = _guestInviteInput.Trim();
        if (AuthStatus?.GuestAuthMode == GuestAuthMode.InviteAndGitHubOAuth)
        {
            PendingOAuthInviteToken = trimmed;
            SetBanner("Invitation staged. Click Continue with GitHub OAuth to complete sign-in.", isError: false);
            return;
        }

        try
        {
            await _api.RedeemGuestInviteAsync(new(trimmed), cancellationToken).ConfigureAwait(false);
            GuestInviteInput = string.Empty;
            await RefreshAuthenticatedStateAsync(cancellationToken).ConfigureAwait(false);
            SetBanner("Invitation redeemed. Welcome to PullRequestReviewer.", isError: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetBanner($"Invitation redemption failed: {ex.Message}", isError: true);
        }
    }

    /// <summary>Clears active session cookies and returns to the authentication gate.</summary>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>A task representing the asynchronous logout.</returns>
    public async Task LogoutAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _api.LogoutAsync(cancellationToken).ConfigureAwait(false);
            Manifest = null;
            ActiveTab = StudioTab.ReviewStudio;
            AuthStatus = await _api.GetAuthStatusAsync(cancellationToken).ConfigureAwait(false);
            SetBanner("Signed out.", isError: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetBanner($"Logout failed: {ex.Message}", isError: true);
        }
    }

    /// <summary>Toggles between dark and light studio themes.</summary>
    public void ToggleTheme() => IsDarkTheme = !IsDarkTheme;

    /// <summary>Dismisses the current status banner.</summary>
    public void ClearBanner() => StatusBanner = null;

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Reviews.Dispose();

    /// <summary>Reloads authentication status and refreshes workspace data when signed in.</summary>
    /// <param name="cancellationToken">Cancels the HTTP calls.</param>
    /// <returns>A task representing the refresh.</returns>
    private async Task RefreshAuthenticatedStateAsync(CancellationToken cancellationToken)
    {
        var status = await _api.GetAuthStatusAsync(cancellationToken).ConfigureAwait(false);
        AuthStatus = status;
        this.RaisePropertyChanged(nameof(IsOwner));
        this.RaisePropertyChanged(nameof(IsAuthenticated));

        if (!IsAuthenticated)
        {
            return;
        }

        await Reviews.RefreshWorkspaceAsync(cancellationToken).ConfigureAwait(false);
        Manifest = await _api.GetAgentManifestAsync(cancellationToken).ConfigureAwait(false);

        if (IsOwner)
        {
            await Admin.LoadDashboardAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Exchanges an owner bootstrap secret via POST.</summary>
    /// <param name="token">Owner token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the exchange.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task ExchangeOwnerTokenInternalAsync(string token, CancellationToken cancellationToken) =>
        _api.EstablishOwnerSessionAsync(new(token), cancellationToken);

    /// <summary>Processes an <c>#invite=</c> fragment secret according to the host's guest auth policy.</summary>
    /// <param name="inviteSecret">Raw invite secret.</param>
    /// <param name="status">Current host auth status.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the redemption.</returns>
    private async Task HandleFragmentInviteAsync(
        string inviteSecret,
        AuthStatusResponse status,
        CancellationToken cancellationToken)
    {
        if (status.GuestAuthMode == GuestAuthMode.InviteAndGitHubOAuth)
        {
            PendingOAuthInviteToken = inviteSecret;
            GuestInviteInput = inviteSecret;
            SetBanner("Invite link detected. Complete GitHub OAuth sign-in below to verify your identity.", isError: false);
            return;
        }

        await _api.RedeemGuestInviteAsync(new(inviteSecret), cancellationToken).ConfigureAwait(false);
        SetBanner("Redeemed one-time invitation link into an encrypted session.", isError: false);
    }

    /// <summary>Sets the top-level banner text and error state.</summary>
    /// <param name="message">Banner text.</param>
    /// <param name="isError">Whether the message indicates an error.</param>
    private void SetBanner(string message, bool isError)
    {
        IsErrorBanner = isError;
        StatusBanner = message;
        this.RaisePropertyChanged(nameof(GitHubOAuthLoginUrl));
    }
}
