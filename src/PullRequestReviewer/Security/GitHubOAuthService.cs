// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Security;

/// <summary>Implements PKCE-backed GitHub OAuth sign-in and guest login allow-list verification using Refit.</summary>
[DebuggerDisplay("GitHubOAuthService: Configured={_options.IsConfigured}")]
public sealed class GitHubOAuthService
{
    /// <summary>Random byte length for OAuth state and PKCE verifiers.</summary>
    private const int PkceEntropyBytes = 32;

    /// <summary>Minutes an uncompleted OAuth login state remains valid.</summary>
    private const int PendingStateMinutes = 10;

    /// <summary>Maximum pending OAuth states held simultaneously.</summary>
    private const int MaxPendingStates = 128;

    /// <summary>OAuth configuration.</summary>
    private readonly GitHubOAuthOptions _options;

    /// <summary>Refit client talking to <c>https://github.com</c>.</summary>
    private readonly IGitHubOAuthApi _oauthApi;

    /// <summary>Refit client talking to <c>https://api.github.com</c>.</summary>
    private readonly IGitHubViewerApi _viewerApi;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Case-insensitive set of allowed guest GitHub logins.</summary>
    private readonly HashSet<string> _allowedLogins;

    /// <summary>Synchronizes pending PKCE state entries.</summary>
    private readonly Lock _gate = new();

    /// <summary>Pending PKCE states keyed by OAuth <c>state</c> token.</summary>
    private readonly Dictionary<string, PendingOAuthState> _pendingStates = [with(StringComparer.Ordinal)];

    /// <summary>Initializes a new instance of the <see cref="GitHubOAuthService"/> class.</summary>
    /// <param name="options">The OAuth configuration.</param>
    /// <param name="oauthApi">The Refit OAuth token exchange client.</param>
    /// <param name="viewerApi">The Refit GitHub viewer identity client.</param>
    public GitHubOAuthService(
        GitHubOAuthOptions options,
        IGitHubOAuthApi oauthApi,
        IGitHubViewerApi viewerApi)
        : this(options, oauthApi, viewerApi, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitHubOAuthService"/> class.</summary>
    /// <param name="options">The OAuth configuration.</param>
    /// <param name="oauthApi">The Refit OAuth token exchange client.</param>
    /// <param name="viewerApi">The Refit GitHub viewer identity client.</param>
    /// <param name="timeProvider">The clock provider.</param>
    public GitHubOAuthService(
        GitHubOAuthOptions options,
        IGitHubOAuthApi oauthApi,
        IGitHubViewerApi viewerApi,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(oauthApi);
        ArgumentNullException.ThrowIfNull(viewerApi);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options;
        _oauthApi = oauthApi;
        _viewerApi = viewerApi;
        _timeProvider = timeProvider;

        var logins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var login in options.AllowedGitHubLogins)
        {
            if (!string.IsNullOrWhiteSpace(login))
            {
                _ = logins.Add(login.Trim());
            }
        }

        _allowedLogins = logins;
    }

    /// <summary>Gets a value indicating whether OAuth client credentials are configured.</summary>
    public bool IsConfigured => _options.IsConfigured;

    /// <summary>Checks whether <paramref name="gitHubLogin"/> is in the configured guest GitHub login allow-list.</summary>
    /// <param name="gitHubLogin">The verified GitHub username.</param>
    /// <returns><see langword="true"/> when permitted; otherwise, <see langword="false"/>.</returns>
    public bool IsLoginAllowed(string? gitHubLogin) =>
        !string.IsNullOrWhiteSpace(gitHubLogin) && _allowedLogins.Contains(gitHubLogin.Trim());

    /// <summary>Starts a PKCE S256 GitHub OAuth authorization flow and returns the GitHub authorize redirect URL.</summary>
    /// <param name="callbackUri">The full callback URI pointing back to this server.</param>
    /// <param name="pendingInviteToken">Optional invite token paired in <see cref="GuestAuthMode.InviteAndGitHubOAuth"/> mode.</param>
    /// <returns>The GitHub authorize URL.</returns>
    /// <exception cref="InvalidOperationException">Thrown when GitHub OAuth client credentials are not configured.</exception>
    public Uri CreateAuthorizationChallenge(Uri callbackUri, string? pendingInviteToken)
    {
        ArgumentNullException.ThrowIfNull(callbackUri);
        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("GitHub OAuth ClientId and ClientSecret are not configured.");
        }

        var state = GenerateSecret();
        var verifier = GenerateSecret();
        var challenge = ComputeS256Challenge(verifier);
        var expiresAt = _timeProvider.GetUtcNow().AddMinutes(PendingStateMinutes);

        lock (_gate)
        {
            PruneExpiredLocked();
            _pendingStates[state] = new(verifier, callbackUri.ToString(), pendingInviteToken, expiresAt);
        }

        var query = string.Join(
            "&",
            $"client_id={Uri.EscapeDataString(_options.ClientId!.Trim())}",
            $"redirect_uri={Uri.EscapeDataString(callbackUri.ToString())}",
            "scope=read%3Auser",
            $"state={Uri.EscapeDataString(state)}",
            $"code_challenge={Uri.EscapeDataString(challenge)}",
            "code_challenge_method=S256");

        return new($"https://github.com/login/oauth/authorize?{query}");
    }

    /// <summary>Completes the OAuth callback, verifies PKCE state, fetches the GitHub user, and checks the allow-list.</summary>
    /// <param name="code">The temporary authorization code from GitHub.</param>
    /// <param name="state">The anti-CSRF state parameter.</param>
    /// <param name="cancellationToken">Cancels Refit HTTP calls.</param>
    /// <returns>The verified GitHub login and any paired invitation token, or <see langword="null"/> when rejected.</returns>
    public async Task<(string GitHubLogin, string? PairedInviteToken)?> CompleteCallbackAsync(
        string? code,
        string? state,
        CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        if (!TryConsumeState(state.Trim(), out var pending))
        {
            return null;
        }

        var tokenResponse = await _oauthApi.ExchangeCodeAsync(
            _options.ClientId!.Trim(),
            _options.ClientSecret!.Trim(),
            code.Trim(),
            pending.RedirectUri,
            pending.CodeVerifier,
            cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(tokenResponse.AccessToken))
        {
            return null;
        }

        var viewer = await _viewerApi
            .GetCurrentUserAsync(tokenResponse.AccessToken, cancellationToken)
            .ConfigureAwait(false);

        return IsLoginAllowed(viewer.Login)
            ? (viewer.Login, pending.PendingInviteToken)
            : null;
    }

    /// <summary>Generates a 256-bit base64url random string.</summary>
    /// <returns>Computed result value.</returns>
    private static string GenerateSecret()
    {
        Span<byte> bytes = stackalloc byte[PkceEntropyBytes];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>Computes the RFC 7636 S256 PKCE code challenge.</summary>
    /// <param name="verifier">Input verifier value.</param>
    /// <returns>Computed result value.</returns>
    private static string ComputeS256Challenge(string verifier)
    {
        Span<byte> digest = stackalloc byte[PkceEntropyBytes];
        _ = SHA256.HashData(Encoding.ASCII.GetBytes(verifier), digest);
        return Base64Url.EncodeToString(digest);
    }

    /// <summary>Atomically removes and validates a pending OAuth state entry.</summary>
    /// <param name="state">Input state value.</param>
    /// <param name="pending">Input pending value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private bool TryConsumeState(string state, out PendingOAuthState pending)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_pendingStates.Remove(state, out var found) || now >= found.ExpiresAt)
            {
                pending = default!;
                return false;
            }

            pending = found;
            return true;
        }
    }

    /// <summary>Prunes expired or excess pending PKCE entries while holding <see cref="_gate"/>.</summary>
    private void PruneExpiredLocked()
    {
        var now = _timeProvider.GetUtcNow();
        var expiredKeys = new List<string>();
        foreach (var pair in _pendingStates)
        {
            if (now >= pair.Value.ExpiresAt)
            {
                expiredKeys.Add(pair.Key);
            }
        }

        foreach (var key in expiredKeys)
        {
            _ = _pendingStates.Remove(key);
        }

        if (_pendingStates.Count >= MaxPendingStates)
        {
            _pendingStates.Clear();
        }
    }

    /// <summary>Stores PKCE verifier and redirect URI for an in-flight OAuth challenge.</summary>
    /// <param name="CodeVerifier">PKCE S256 code verifier string.</param>
    /// <param name="RedirectUri">OAuth callback redirect URI.</param>
    /// <param name="PendingInviteToken">Optional paired guest invitation token.</param>
    /// <param name="ExpiresAt">UTC expiration timestamp.</param>
    private sealed record PendingOAuthState(
        string CodeVerifier,
        string RedirectUri,
        string? PendingInviteToken,
        DateTimeOffset ExpiresAt);
}
