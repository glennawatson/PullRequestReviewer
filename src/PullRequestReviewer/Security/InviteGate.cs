// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace PullRequestReviewer.Security;

/// <summary>Mints, redeems and revokes SHA-256 hashed single-use invite links and guest session tokens, exposing a reactive <see cref="Invites"/> stream.</summary>
[DebuggerDisplay("InviteGate: Invites={CurrentInvites.Count}")]
public sealed class InviteGate : IDisposable
{
    /// <summary>Byte length of generated random tokens.</summary>
    private const int TokenRandomBytes = 24;

    /// <summary>Default lifetime in hours for a redeemed guest session cookie.</summary>
    private const int GuestSessionHours = 8;

    /// <summary>Character length of short invitation identifiers.</summary>
    private const int InviteIdLength = 10;

    /// <summary>Fallback lifetime in minutes when a non-positive duration is supplied.</summary>
    private const int FallbackInviteMinutes = 15;

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Synchronizes invite and session tables.</summary>
    private readonly Lock _lock = new();

    /// <summary>Stored invites keyed by short ID.</summary>
    private readonly Dictionary<string, StoredInvite> _invites = [with(StringComparer.Ordinal)];

    /// <summary>Active guest sessions keyed by SHA-256 hex of the session token.</summary>
    private readonly Dictionary<string, GuestSession> _sessions = [with(StringComparer.Ordinal)];

    /// <summary>Replays active invite metadata to Admin Mode subscribers.</summary>
    private readonly BehaviorSignal<IReadOnlyList<InviteRecord>> _invitesSignal = new([]);

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="InviteGate"/> class using <see cref="TimeProvider.System"/>.</summary>
    public InviteGate()
        : this(TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="InviteGate"/> class.</summary>
    /// <param name="timeProvider">Clock provider.</param>
    public InviteGate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Gets the current list of invitations.</summary>
    public IReadOnlyList<InviteRecord> CurrentInvites => _invitesSignal.Value;

    /// <summary>Gets an observable stream emitting the current invitations and every mint/redeem/revoke change.</summary>
    public IObservable<IReadOnlyList<InviteRecord>> Invites => _invitesSignal;

    /// <summary>Mints a new single-use <c>prr_...</c> invitation token valid for <paramref name="lifetime"/>.</summary>
    /// <param name="label">Guest label.</param>
    /// <param name="lifetime">Time window in which the link can be redeemed.</param>
    /// <returns>Minted metadata record and raw secret token.</returns>
    public (InviteRecord Record, string SecretToken) MintInvite(string label, TimeSpan lifetime)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? "guest" : label.Trim();
        var id = Guid.NewGuid().ToString("N")[..InviteIdLength];
        var rawToken = $"prr_{CreateUrlSafeSecret()}";
        var tokenHash = HashToken(rawToken);
        var expiresAt = _timeProvider.GetUtcNow().Add(lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromMinutes(FallbackInviteMinutes));

        InviteRecord record;
        IReadOnlyList<InviteRecord> snapshot;
        lock (_lock)
        {
            var entry = new StoredInvite(id, cleanLabel, tokenHash, expiresAt);
            _invites[id] = entry;
            record = entry.ToRecord();
            snapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(snapshot);
        return (record, rawToken);
    }

    /// <summary>Redeems a single-use <c>prr_...</c> invitation into an expiring guest session token (<c>prs_...</c>).</summary>
    /// <param name="inviteToken">Raw invitation token.</param>
    /// <param name="sessionToken">Issued session cookie token on success.</param>
    /// <param name="guestLabel">Authenticated guest label on success.</param>
    /// <returns><see langword="true"/> when redeemed; <see langword="false"/> if invalid, expired or already used.</returns>
    public bool TryRedeemInvite(
        string? inviteToken,
        [NotNullWhen(true)] out string? sessionToken,
        [NotNullWhen(true)] out string? guestLabel)
    {
        sessionToken = null;
        guestLabel = null;
        if (string.IsNullOrWhiteSpace(inviteToken))
        {
            return false;
        }

        var candidateHash = HashToken(inviteToken.Trim());
        var now = _timeProvider.GetUtcNow();
        IReadOnlyList<InviteRecord>? updatedSnapshot = null;

        lock (_lock)
        {
            StoredInvite? matched = null;
            foreach (var item in _invites.Values)
            {
                if (!FixedTimeEqualsHex(item.TokenHash, candidateHash))
                {
                    continue;
                }

                matched = item;
                break;
            }

            if (matched is null || matched.Redeemed || now >= matched.ExpiresAt)
            {
                return false;
            }

            matched.Redeemed = true;
            var issuedSession = $"prs_{CreateUrlSafeSecret()}";
            _sessions[HashToken(issuedSession)] = new(matched.Id, matched.Label, now.AddHours(GuestSessionHours));

            sessionToken = issuedSession;
            guestLabel = matched.Label;
            updatedSnapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(updatedSnapshot);
        return true;
    }

    /// <summary>Validates an active guest session cookie token.</summary>
    /// <param name="sessionToken">Raw session cookie value.</param>
    /// <param name="guestLabel">Resolved guest label when valid.</param>
    /// <returns><see langword="true"/> when the session is valid and unexpired.</returns>
    public bool TryValidateSession(string? sessionToken, [NotNullWhen(true)] out string? guestLabel)
    {
        guestLabel = null;
        if (string.IsNullOrWhiteSpace(sessionToken))
        {
            return false;
        }

        var hash = HashToken(sessionToken.Trim());
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            if (_sessions.TryGetValue(hash, out var session) && now < session.ExpiresAt)
            {
                guestLabel = session.Label;
                return true;
            }

            _ = _sessions.Remove(hash);
            return false;
        }
    }

    /// <summary>Revokes a single invitation and any guest session redeemed from it.</summary>
    /// <param name="inviteId">Invitation ID.</param>
    /// <returns><see langword="true"/> when removed.</returns>
    public bool RevokeInvite(string inviteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteId);
        IReadOnlyList<InviteRecord>? snapshot = null;

        lock (_lock)
        {
            if (!_invites.Remove(inviteId))
            {
                return false;
            }

            RemoveSessionsForInviteLocked(inviteId);
            snapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(snapshot);
        return true;
    }

    /// <summary>Revokes every invitation and active guest session immediately.</summary>
    public void RevokeAll()
    {
        lock (_lock)
        {
            _invites.Clear();
            _sessions.Clear();
        }

        _invitesSignal.OnNext([]);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _invitesSignal.Dispose();
        }
    }

    /// <summary>Generates a URL-safe random token body.</summary>
    /// <returns>Base64url random string.</returns>
    private static string CreateUrlSafeSecret()
    {
        Span<byte> bytes = stackalloc byte[TokenRandomBytes];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Computes a lowercase SHA-256 hex digest of <paramref name="rawToken"/>.</summary>
    /// <param name="rawToken">Raw secret token.</param>
    /// <returns>SHA-256 hex digest.</returns>
    private static string HashToken(string rawToken)
    {
        var utf8 = Encoding.UTF8.GetBytes(rawToken);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        _ = SHA256.HashData(utf8, digest);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>Compares two hex digests in constant time.</summary>
    /// <param name="left">First hex string.</param>
    /// <param name="right">Second hex string.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool FixedTimeEqualsHex(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(
            MemoryMarshalAsBytes(left),
            MemoryMarshalAsBytes(right));

    /// <summary>Views a string's UTF-16 chars as bytes for constant-time comparison.</summary>
    /// <param name="text">Input string.</param>
    /// <returns>Read-only byte span.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> MemoryMarshalAsBytes(string text) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan());

    /// <summary>Removes all guest sessions originating from <paramref name="inviteId"/>.</summary>
    /// <param name="inviteId">Invitation ID.</param>
    private void RemoveSessionsForInviteLocked(string inviteId)
    {
        List<string>? keys = null;
        foreach (var pair in _sessions)
        {
            if (!string.Equals(pair.Value.InviteId, inviteId, StringComparison.Ordinal))
            {
                continue;
            }

            keys ??= [];
            keys.Add(pair.Key);
        }

        if (keys is null)
        {
            return;
        }

        foreach (var key in keys)
        {
            _ = _sessions.Remove(key);
        }
    }

    /// <summary>Builds a sorted snapshot of stored invites while holding <see cref="_lock"/>.</summary>
    /// <returns>Immutable invite list.</returns>
    private List<InviteRecord> SnapshotLocked()
    {
        var list = new List<InviteRecord>(_invites.Count);
        foreach (var entry in _invites.Values)
        {
            list.Add(entry.ToRecord());
        }

        list.Sort(static (a, b) => b.ExpiresAt.CompareTo(a.ExpiresAt));
        return list;
    }

    /// <summary>Mutable invite record held inside <see cref="InviteGate"/>.</summary>
    /// <param name="id">Short invite identifier.</param>
    /// <param name="label">Guest label.</param>
    /// <param name="tokenHash">SHA-256 hex digest of the raw token.</param>
    /// <param name="expiresAt">UTC expiration timestamp.</param>
    private sealed class StoredInvite(string id, string label, string tokenHash, DateTimeOffset expiresAt)
    {
        /// <summary>Gets the invite ID.</summary>
        public string Id { get; } = id;

        /// <summary>Gets the guest label.</summary>
        public string Label { get; } = label;

        /// <summary>Gets the SHA-256 token hash.</summary>
        public string TokenHash { get; } = tokenHash;

        /// <summary>Gets the expiration timestamp.</summary>
        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        /// <summary>Gets or sets a value indicating whether the invite was redeemed.</summary>
        public bool Redeemed { get; set; }

        /// <summary>Projects this entry to a public <see cref="InviteRecord"/>.</summary>
        /// <returns>Public invite record.</returns>
        public InviteRecord ToRecord() => new(Id, Label, ExpiresAt, Redeemed);
    }

    /// <summary>Represents an active redeemed guest session.</summary>
    /// <param name="InviteId">Originating invite identifier.</param>
    /// <param name="Label">Authenticated guest label.</param>
    /// <param name="ExpiresAt">UTC session expiration timestamp.</param>
    private sealed record GuestSession(string InviteId, string Label, DateTimeOffset ExpiresAt);
}
