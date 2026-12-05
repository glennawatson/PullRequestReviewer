// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace PullRequestReviewer.Security;

/// <summary>Manages owner bootstrap credentials, short-lived SHA-256 hashed guest invites, and constant-time verification.</summary>
[DebuggerDisplay("InviteTokenService: RemoteEnabled={IsRemoteAccessEnabled}")]
public sealed class InviteTokenService
{
    /// <summary>Default maximum redemptions (single-use by default).</summary>
    private const int DefaultMaxUsesValue = 1;

    /// <summary>Default authenticated session duration in hours after redeeming an invitation.</summary>
    private const int DefaultSessionHoursValue = 2;

    /// <summary>Byte length of random entropy per secret.</summary>
    private const int SecretByteLength = 32;

    /// <summary>SHA-256 hash output length in bytes.</summary>
    private const int Sha256ByteLength = 32;

    /// <summary>Character length of public invite and session identifiers.</summary>
    private const int PublicIdLength = 12;

    /// <summary>Maximum allowed invite duration in hours.</summary>
    private const int MaxInviteHours = 24;

    /// <summary>Wire prefix for raw guest invite tokens.</summary>
    private const string InvitePrefix = "prr_";

    /// <summary>Wire prefix for redeemed guest session cookies or tokens.</summary>
    private const string SessionPrefix = "prs_";

    /// <summary>Maximum lifetime allowed for an invite.</summary>
    private static readonly TimeSpan MaxInviteLifetime = TimeSpan.FromHours(MaxInviteHours);

    /// <summary>Clock provider used to enforce invite and session expirations.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>SHA-256 hash of the local owner bootstrap secret.</summary>
    private readonly byte[] _ownerSecretHash;

    /// <summary>Synchronizes access to invite and session tables.</summary>
    private readonly Lock _gate = new();

    /// <summary>Active and historical invites keyed by public invite identifier.</summary>
    private readonly Dictionary<string, StoredInvite> _invites = [with(StringComparer.Ordinal)];

    /// <summary>Active guest browser sessions keyed by session identifier.</summary>
    private readonly Dictionary<string, StoredSession> _sessions = [with(StringComparer.Ordinal)];

    /// <summary>Whether remote guest access is currently permitted.</summary>
    private bool _remoteAccessEnabled;

    /// <summary>Initializes a new instance of the <see cref="InviteTokenService"/> class.</summary>
    public InviteTokenService()
        : this(TimeProvider.System, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="InviteTokenService"/> class.</summary>
    /// <param name="timeProvider">Clock provider for deterministic expiry testing.</param>
    /// <param name="explicitOwnerToken">Optional explicit owner secret; when null, generates a random 256-bit secret.</param>
    public InviteTokenService(TimeProvider timeProvider, string? explicitOwnerToken)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
        OwnerBootstrapToken = string.IsNullOrWhiteSpace(explicitOwnerToken)
            ? GenerateUrlSafeSecret()
            : explicitOwnerToken.Trim();
        _ownerSecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(OwnerBootstrapToken));
    }

    /// <summary>Gets the default maximum redemptions (single-use by default).</summary>
    public static int DefaultMaxUses => DefaultMaxUsesValue;

    /// <summary>Gets the default authenticated session duration in hours after redeeming an invitation.</summary>
    public static int DefaultSessionHours => DefaultSessionHoursValue;

    /// <summary>Gets the local owner bootstrap token generated for this host process.</summary>
    public string OwnerBootstrapToken { get; }

    /// <summary>Gets a value indicating whether remote guest requests are currently permitted.</summary>
    public bool IsRemoteAccessEnabled
    {
        get
        {
            lock (_gate)
            {
                return _remoteAccessEnabled;
            }
        }
    }

    /// <summary>Checks whether <paramref name="principal"/> is permitted to access <paramref name="owner"/>/<paramref name="repository"/>.</summary>
    /// <param name="principal">The guest principal.</param>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repository">The repository name.</param>
    /// <returns><see langword="true"/> when unscoped or matching the scoped repository.</returns>
    public static bool IsRepositoryPermittedForGuest(GuestSessionPrincipal principal, string owner, string repository)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (string.IsNullOrWhiteSpace(principal.ScopedRepository))
        {
            return true;
        }

        var target = $"{owner}/{repository}";
        return string.Equals(principal.ScopedRepository, target, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Enables or disables remote guest access without revoking existing invites.</summary>
    /// <param name="enabled"><see langword="true"/> to accept valid guest credentials; otherwise, <see langword="false"/>.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetRemoteAccessEnabled(bool enabled) => SetRemoteAccessEnabled(enabled, revokeAllGuests: false);

    /// <summary>Enables or disables remote guest access and optionally revokes all guest credentials.</summary>
    /// <param name="enabled"><see langword="true"/> to accept valid guest credentials; otherwise, <see langword="false"/>.</param>
    /// <param name="revokeAllGuests"><see langword="true"/> to revoke all existing invites and sessions.</param>
    public void SetRemoteAccessEnabled(bool enabled, bool revokeAllGuests)
    {
        lock (_gate)
        {
            _remoteAccessEnabled = enabled;
            if (!revokeAllGuests)
            {
                return;
            }

            foreach (var invite in _invites.Values)
            {
                invite.IsRevoked = true;
            }

            _sessions.Clear();
        }
    }

    /// <summary>Verifies whether <paramref name="candidate"/> matches the local owner bootstrap token in constant time.</summary>
    /// <param name="candidate">The bearer or header token supplied by a local caller.</param>
    /// <returns><see langword="true"/> when valid; otherwise, <see langword="false"/>.</returns>
    public bool VerifyOwnerToken(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        Span<byte> digest = stackalloc byte[Sha256ByteLength];
        var bytes = Encoding.UTF8.GetBytes(candidate.Trim());
        _ = SHA256.HashData(bytes, digest);
        return CryptographicOperations.FixedTimeEquals(digest, _ownerSecretHash);
    }

    /// <summary>Mints a new short-lived cryptographic invite token using default redemption limits.</summary>
    /// <param name="label">A short label identifying who received the invite.</param>
    /// <param name="ttl">How long the token remains valid.</param>
    /// <returns>The one-time raw secret and its stored descriptor.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MintedInviteToken MintInvite(string label, TimeSpan ttl) =>
        MintInvite(label, ttl, DefaultMaxUsesValue, null);

    /// <summary>Mints a new short-lived cryptographic invite token for a guest.</summary>
    /// <param name="label">A short label identifying who received the invite.</param>
    /// <param name="ttl">How long the token remains valid (clamped between 1 minute and 24 hours).</param>
    /// <param name="maxUses">The maximum number of redemptions allowed.</param>
    /// <param name="scopedRepository">Optional <c>owner/repo</c> scope limit.</param>
    /// <returns>The one-time raw secret and its stored descriptor.</returns>
    public MintedInviteToken MintInvite(
        string label,
        TimeSpan ttl,
        int maxUses,
        string? scopedRepository)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxUses);

        var effectiveTtl = ClampInviteLifetime(ttl);
        var now = _timeProvider.GetUtcNow();
        var inviteId = Guid.NewGuid().ToString("N")[..PublicIdLength];
        var wireToken = $"{InvitePrefix}{inviteId}_{GenerateUrlSafeSecret()}";
        var secretHash = SHA256.HashData(Encoding.UTF8.GetBytes(wireToken));
        var normalizedScope = string.IsNullOrWhiteSpace(scopedRepository) ? null : scopedRepository.Trim();

        var stored = new StoredInvite(
            inviteId,
            label.Trim(),
            secretHash,
            now,
            now + effectiveTtl,
            maxUses,
            normalizedScope);

        lock (_gate)
        {
            _invites[inviteId] = stored;
            return new(wireToken, stored.ToDescriptor());
        }
    }

    /// <summary>Exchanges a raw invite token for a browser session token using the default session duration.</summary>
    /// <param name="rawInviteToken">The wire invite token (<c>prr_...</c>).</param>
    /// <param name="sessionToken">The minted session bearer/cookie secret when valid.</param>
    /// <param name="principal">The resulting guest session principal.</param>
    /// <returns><see langword="true"/> when the invite token is valid, unrevoked, unexpired and within its use budget.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRedeemInviteForSession(
        string? rawInviteToken,
        [NotNullWhen(true)] out string? sessionToken,
        [NotNullWhen(true)] out GuestSessionPrincipal? principal) =>
        TryRedeemInviteForSession(rawInviteToken, TimeSpan.FromHours(DefaultSessionHoursValue), out sessionToken, out principal);

    /// <summary>Exchanges a raw invite token for a browser session token with an independent session lifetime.</summary>
    /// <param name="rawInviteToken">The wire invite token (<c>prr_...</c>).</param>
    /// <param name="sessionLifetime">Independent lifetime of the authenticated session once redeemed.</param>
    /// <param name="sessionToken">The minted session bearer/cookie secret when valid.</param>
    /// <param name="principal">The resulting guest session principal.</param>
    /// <returns><see langword="true"/> when the invite token is valid, unrevoked, unexpired and within its use budget.</returns>
    public bool TryRedeemInviteForSession(
        string? rawInviteToken,
        TimeSpan sessionLifetime,
        [NotNullWhen(true)] out string? sessionToken,
        [NotNullWhen(true)] out GuestSessionPrincipal? principal)
    {
        sessionToken = null;
        principal = null;

        if (!TryValidateOrConsumeInvite(rawInviteToken, consumeUse: true, out var matchedInvite))
        {
            return false;
        }

        var effectiveSessionTtl = ClampInviteLifetime(sessionLifetime);
        var sessionExpiresAt = _timeProvider.GetUtcNow() + effectiveSessionTtl;
        var sessionId = Guid.NewGuid().ToString("N")[..PublicIdLength];
        var rawSessionSecret = $"{SessionPrefix}{sessionId}_{GenerateUrlSafeSecret()}";
        var sessionHash = SHA256.HashData(Encoding.UTF8.GetBytes(rawSessionSecret));

        var sessionPrincipal = new GuestSessionPrincipal(
            sessionId,
            matchedInvite.InviteId,
            matchedInvite.Label,
            sessionExpiresAt,
            matchedInvite.ScopedRepository);

        lock (_gate)
        {
            _sessions[sessionId] = new(sessionHash, sessionPrincipal);
        }

        sessionToken = rawSessionSecret;
        principal = sessionPrincipal;
        return true;
    }

    /// <summary>Validates an existing guest session token or a direct one-shot invite bearer token.</summary>
    /// <param name="bearerOrSessionToken">The session cookie or <c>Authorization: Bearer</c> value.</param>
    /// <param name="consumeInviteIfDirect">Whether a direct <c>prr_</c> token consumes one use.</param>
    /// <param name="principal">The resolved guest principal when valid.</param>
    /// <returns><see langword="true"/> when valid and remote access is currently open; otherwise, <see langword="false"/>.</returns>
    public bool TryValidateGuestCredential(
        string? bearerOrSessionToken,
        bool consumeInviteIfDirect,
        [NotNullWhen(true)] out GuestSessionPrincipal? principal)
    {
        principal = null;
        if (string.IsNullOrWhiteSpace(bearerOrSessionToken))
        {
            return false;
        }

        var trimmed = bearerOrSessionToken.Trim();
        if (trimmed.StartsWith(SessionPrefix, StringComparison.Ordinal))
        {
            return TryValidateSessionSecret(trimmed, out principal);
        }

        if (!trimmed.StartsWith(InvitePrefix, StringComparison.Ordinal)
            || !TryValidateOrConsumeInvite(trimmed, consumeInviteIfDirect, out var invite))
        {
            return false;
        }

        principal = new(
            $"direct-{invite.InviteId}",
            invite.InviteId,
            invite.Label,
            invite.ExpiresAt,
            invite.ScopedRepository);
        return true;
    }

    /// <summary>Creates a browser session token for a guest verified via GitHub OAuth allow-list.</summary>
    /// <param name="gitHubLogin">The verified GitHub login.</param>
    /// <param name="sessionLifetime">Session validity duration.</param>
    /// <param name="scopedRepository">Optional <c>owner/repo</c> scope limit.</param>
    /// <returns>The raw session secret and guest principal.</returns>
    public (string SessionToken, GuestSessionPrincipal Principal) CreateOAuthGuestSession(
        string gitHubLogin,
        TimeSpan sessionLifetime,
        string? scopedRepository)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitHubLogin);

        var effectiveTtl = ClampInviteLifetime(sessionLifetime);
        var expiresAt = _timeProvider.GetUtcNow() + effectiveTtl;
        var sessionId = Guid.NewGuid().ToString("N")[..PublicIdLength];
        var rawSessionSecret = $"{SessionPrefix}{sessionId}_{GenerateUrlSafeSecret()}";
        var sessionHash = SHA256.HashData(Encoding.UTF8.GetBytes(rawSessionSecret));

        var principal = new GuestSessionPrincipal(
            sessionId,
            $"oauth-{gitHubLogin.Trim()}",
            $"github:{gitHubLogin.Trim()}",
            expiresAt,
            string.IsNullOrWhiteSpace(scopedRepository) ? null : scopedRepository.Trim());

        lock (_gate)
        {
            _sessions[sessionId] = new(sessionHash, principal);
        }

        return (rawSessionSecret, principal);
    }

    /// <summary>Lists all invite tokens ordered newest first.</summary>
    /// <returns>The invite descriptors.</returns>
    public IReadOnlyList<InviteTokenDescriptor> ListInvites()
    {
        lock (_gate)
        {
            var list = new List<InviteTokenDescriptor>(_invites.Count);
            foreach (var invite in _invites.Values)
            {
                list.Add(invite.ToDescriptor());
            }

            list.Sort(static (left, right) => right.CreatedAt.CompareTo(left.CreatedAt));
            return list;
        }
    }

    /// <summary>Revokes a specific invite token and any guest sessions derived from it.</summary>
    /// <param name="inviteId">The public invite identifier.</param>
    /// <returns><see langword="true"/> when found and revoked; otherwise, <see langword="false"/>.</returns>
    public bool RevokeInvite(string inviteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);

        lock (_gate)
        {
            if (!_invites.TryGetValue(inviteId, out var invite))
            {
                return false;
            }

            invite.IsRevoked = true;
            RemoveSessionsForInvite(inviteId);
            return true;
        }
    }

    /// <summary>Clamps a requested invite duration between 1 minute and <see cref="MaxInviteLifetime"/>.</summary>
    /// <param name="requested">Input requested value.</param>
    /// <returns>Computed result value.</returns>
    private static TimeSpan ClampInviteLifetime(TimeSpan requested)
    {
        if (requested < TimeSpan.FromMinutes(1))
        {
            return TimeSpan.FromMinutes(1);
        }

        return requested > MaxInviteLifetime ? MaxInviteLifetime : requested;
    }

    /// <summary>Generates a URL-safe base64 256-bit cryptographic secret.</summary>
    /// <returns>Computed result value.</returns>
    private static string GenerateUrlSafeSecret()
    {
        Span<byte> raw = stackalloc byte[SecretByteLength];
        RandomNumberGenerator.Fill(raw);
        return Base64Url.EncodeToString(raw);
    }

    /// <summary>Extracts the public identifier segment following <paramref name="expectedPrefix"/>.</summary>
    /// <param name="value">Wire token text.</param>
    /// <param name="expectedPrefix">Input expected prefix value.</param>
    /// <param name="id">Input id value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryExtractIdPrefix(string value, string expectedPrefix, [NotNullWhen(true)] out string? id)
    {
        id = null;
        if (!value.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = value.AsSpan()[expectedPrefix.Length..];
        var underscore = rest.IndexOf('_');
        if (underscore <= 0)
        {
            return false;
        }

        id = rest[..underscore].ToString();
        return true;
    }

    /// <summary>Removes all cached guest sessions linked to <paramref name="inviteId"/> while holding <see cref="_gate"/>.</summary>
    /// <param name="inviteId">Input invite id value.</param>
    private void RemoveSessionsForInvite(string inviteId)
    {
        var keysToRemove = new List<string>();
        foreach (var pair in _sessions)
        {
            if (string.Equals(pair.Value.Principal.OriginInviteId, inviteId, StringComparison.Ordinal))
            {
                keysToRemove.Add(pair.Key);
            }
        }

        foreach (var key in keysToRemove)
        {
            _ = _sessions.Remove(key);
        }
    }

    /// <summary>Validates and optionally increments usage of a raw <c>prr_</c> invite string.</summary>
    /// <param name="rawInvite">Input raw invite value.</param>
    /// <param name="consumeUse"><see langword="true"/> to enable consume use; otherwise, <see langword="false"/>.</param>
    /// <param name="matched">Input matched value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private bool TryValidateOrConsumeInvite(
        string? rawInvite,
        bool consumeUse,
        [NotNullWhen(true)] out StoredInvite? matched)
    {
        matched = null;
        if (string.IsNullOrWhiteSpace(rawInvite))
        {
            return false;
        }

        var trimmed = rawInvite.Trim();
        if (!TryExtractIdPrefix(trimmed, InvitePrefix, out var inviteId))
        {
            return false;
        }

        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        var now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (!_remoteAccessEnabled
                || !_invites.TryGetValue(inviteId, out var stored)
                || !CryptographicOperations.FixedTimeEquals(candidateHash, stored.SecretHash)
                || stored.IsRevoked
                || now >= stored.ExpiresAt
                || stored.UsesCount >= stored.MaxUses)
            {
                return false;
            }

            if (consumeUse)
            {
                stored.UsesCount++;
            }

            matched = stored;
            return true;
        }
    }

    /// <summary>Validates a redeemed <c>prs_</c> session cookie or bearer value.</summary>
    /// <param name="trimmedSession">Input trimmed session value.</param>
    /// <param name="principal">Input principal value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private bool TryValidateSessionSecret(
        string trimmedSession,
        [NotNullWhen(true)] out GuestSessionPrincipal? principal)
    {
        principal = null;
        if (!TryExtractIdPrefix(trimmedSession, SessionPrefix, out var sessionId))
        {
            return false;
        }

        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmedSession));
        var now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (!_remoteAccessEnabled
                || !_sessions.TryGetValue(sessionId, out var stored)
                || !CryptographicOperations.FixedTimeEquals(candidateHash, stored.SecretHash))
            {
                return false;
            }

            var originRevoked = _invites.TryGetValue(stored.Principal.OriginInviteId, out var origin) && origin.IsRevoked;
            if (now >= stored.Principal.ExpiresAt || originRevoked)
            {
                _ = _sessions.Remove(sessionId);
                return false;
            }

            principal = stored.Principal;
            return true;
        }
    }

    /// <summary>Holds mutable usage and revocation state for a single invite.</summary>
    /// <param name="inviteId">Public invite identifier.</param>
    /// <param name="label">Display label.</param>
    /// <param name="secretHash">SHA-256 wire token digest.</param>
    /// <param name="createdAt">Creation UTC timestamp.</param>
    /// <param name="expiresAt">Expiration UTC timestamp.</param>
    /// <param name="maxUses">Maximum allowed redemptions.</param>
    /// <param name="scopedRepository">Optional repository scope.</param>
    private sealed class StoredInvite(
        string inviteId,
        string label,
        byte[] secretHash,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt,
        int maxUses,
        string? scopedRepository)
    {
        /// <summary>Gets the public invite identifier.</summary>
        public string InviteId { get; } = inviteId;

        /// <summary>Gets the invite label.</summary>
        public string Label { get; } = label;

        /// <summary>Gets the SHA-256 hash of the wire token.</summary>
        public byte[] SecretHash { get; } = secretHash;

        /// <summary>Gets the creation timestamp.</summary>
        public DateTimeOffset CreatedAt { get; } = createdAt;

        /// <summary>Gets the expiration timestamp.</summary>
        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        /// <summary>Gets the maximum allowed redemptions.</summary>
        public int MaxUses { get; } = maxUses;

        /// <summary>Gets or sets the current redemption count.</summary>
        public int UsesCount { get; set; }

        /// <summary>Gets the optional repository scope restriction.</summary>
        public string? ScopedRepository { get; } = scopedRepository;

        /// <summary>Gets or sets a value indicating whether the invite has been revoked.</summary>
        public bool IsRevoked { get; set; }

        /// <summary>Projects the stored invite to an immutable public descriptor.</summary>
        /// <returns>Computed result value.</returns>
        public InviteTokenDescriptor ToDescriptor() =>
            new(InviteId, Label, CreatedAt, ExpiresAt, MaxUses, UsesCount, ScopedRepository, IsRevoked);
    }

    /// <summary>Pairs a SHA-256 session digest with its guest principal.</summary>
    /// <param name="SecretHash">SHA-256 session cookie digest.</param>
    /// <param name="Principal">Resolved guest session principal.</param>
    private sealed record StoredSession(byte[] SecretHash, GuestSessionPrincipal Principal);
}
