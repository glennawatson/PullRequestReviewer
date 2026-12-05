// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Security;

/// <summary>Mints, redeems, validates, and revokes reusable SHA-256 hashed collaborator invites and browser session cookies.</summary>
[DebuggerDisplay("InviteGate: Invites={CurrentInvites.Count}")]
public sealed class InviteGate : IDisposable
{
    /// <summary>Byte length of generated random tokens.</summary>
    private const int TokenRandomBytes = 24;

    /// <summary>Longest lifetime in days for a redeemed browser session cookie.</summary>
    private const int SessionCookieDays = 7;

    /// <summary>Character length of short invitation identifiers.</summary>
    private const int InviteIdLength = 10;

    /// <summary>Most live browser sessions kept per invite; the oldest are dropped first.</summary>
    private const int MaxSessionsPerInvite = 10;

    /// <summary>Longest token accepted; real tokens are 36 characters, so anything far longer is rejected before hashing.</summary>
    private const int MaxTokenChars = 128;

    /// <summary>Lifetime used when an invite is minted without one.</summary>
    private static readonly TimeSpan DefaultInviteLifetime = TimeSpan.FromDays(7);

    /// <summary>Longest lifetime an invite may have; every invite expires.</summary>
    private static readonly TimeSpan MaxInviteLifetime = TimeSpan.FromDays(30);

    /// <summary>Clock provider.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Optional file path persisting hashed invites and sessions across restarts.</summary>
    private readonly string? _filePath;

    /// <summary>Synchronizes invite and session tables.</summary>
    private readonly Lock _lock = new();

    /// <summary>Stored invites keyed by short ID.</summary>
    private readonly Dictionary<string, PersistedInviteEntry> _invites = [with(StringComparer.Ordinal)];

    /// <summary>Active guest sessions keyed by SHA-256 hex of the session cookie.</summary>
    private readonly Dictionary<string, PersistedGuestSession> _sessions = [with(StringComparer.Ordinal)];

    /// <summary>Replays active invite metadata to Admin Mode subscribers.</summary>
    private readonly BehaviorSignal<IReadOnlyList<InviteRecord>> _invitesSignal;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="InviteGate"/> class in memory using <see cref="TimeProvider.System"/>.</summary>
    public InviteGate()
        : this(TimeProvider.System, filePath: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="InviteGate"/> class in memory.</summary>
    /// <param name="timeProvider">Clock provider.</param>
    public InviteGate(TimeProvider timeProvider)
        : this(timeProvider, filePath: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="InviteGate"/> class with optional disk persistence.</summary>
    /// <param name="timeProvider">Clock provider.</param>
    /// <param name="filePath">Optional path to persist SHA-256 hashed invites and sessions.</param>
    public InviteGate(TimeProvider timeProvider, string? filePath)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _filePath = string.IsNullOrWhiteSpace(filePath) ? null : Path.GetFullPath(filePath);
        LoadFromDiskIfPresent();
        _invitesSignal = new(SnapshotLocked());
    }

    /// <summary>Gets the default session cookie lifetime in days.</summary>
    public static int DefaultSessionDays => SessionCookieDays;

    /// <summary>Gets the longest lifetime an invite may have.</summary>
    public static TimeSpan MaximumInviteLifetime => MaxInviteLifetime;

    /// <summary>Gets the current list of collaborator invitations.</summary>
    public IReadOnlyList<InviteRecord> CurrentInvites => _invitesSignal.Value;

    /// <summary>Gets an observable stream emitting the current invitations and every mint/use/revoke change.</summary>
    public IObservable<IReadOnlyList<InviteRecord>> Invites => _invitesSignal;

    /// <summary>Mints a reusable collaborator <c>prr_...</c> access token that stays valid until <paramref name="lifetime"/> elapses or the owner revokes it.</summary>
    /// <param name="label">Collaborator label.</param>
    /// <param name="lifetime">Validity duration; <see langword="null"/> or non-positive uses 7 days, and anything over <see cref="MaximumInviteLifetime"/> is capped.</param>
    /// <returns>Minted metadata record and raw secret token.</returns>
    public (InviteRecord Record, string SecretToken) MintInvite(string label, TimeSpan? lifetime)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var cleanLabel = CleanLabel(label);
        var id = Guid.NewGuid().ToString("N")[..InviteIdLength];
        var rawToken = $"prr_{CreateUrlSafeSecret()}";
        var tokenHash = HashToken(rawToken);
        var now = _timeProvider.GetUtcNow();
        var span = lifetime is { } requested && requested > TimeSpan.Zero ? requested : DefaultInviteLifetime;
        var expiresAt = now.Add(span > MaxInviteLifetime ? MaxInviteLifetime : span);

        InviteRecord record;
        IReadOnlyList<InviteRecord> snapshot;
        lock (_lock)
        {
            var entry = new PersistedInviteEntry(id, cleanLabel, tokenHash, now, expiresAt, AccessCount: 0, LastUsedAt: null);
            _invites[id] = entry;
            record = ToPublicRecord(entry);
            PersistLocked();
            snapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(snapshot);
        return (record, rawToken);
    }

    /// <summary>Exchanges a reusable collaborator <c>prr_...</c> invite token for a long-lived browser session cookie (<c>prs_...</c>).</summary>
    /// <param name="inviteToken">Raw collaborator invite token.</param>
    /// <param name="sessionToken">Issued browser session cookie value on success.</param>
    /// <param name="guestLabel">Authenticated collaborator label on success.</param>
    /// <returns><see langword="true"/> when valid and unexpired; <see langword="false"/> if unknown, expired, or revoked.</returns>
    public bool TryRedeemInvite(
        string? inviteToken,
        [NotNullWhen(true)] out string? sessionToken,
        [NotNullWhen(true)] out string? guestLabel)
    {
        sessionToken = null;
        guestLabel = null;
        if (string.IsNullOrWhiteSpace(inviteToken) || inviteToken.Length > MaxTokenChars)
        {
            return false;
        }

        var candidateHash = HashToken(inviteToken.Trim());
        var now = _timeProvider.GetUtcNow();
        IReadOnlyList<InviteRecord>? updatedSnapshot = null;

        lock (_lock)
        {
            if (FindValidInviteLocked(candidateHash, now) is not { } matched)
            {
                return false;
            }

            var updatedInvite = matched with { AccessCount = matched.AccessCount + 1, LastUsedAt = now };
            _invites[matched.Id] = updatedInvite;

            var issuedSession = $"prs_{CreateUrlSafeSecret()}";
            var sessionHash = HashToken(issuedSession);
            var cookieExpiry = matched.ExpiresAt < now.AddDays(SessionCookieDays)
                ? matched.ExpiresAt
                : now.AddDays(SessionCookieDays);

            RemoveExpiredSessionsLocked(now);
            TrimSessionsForInviteLocked(matched.Id);
            _sessions[sessionHash] = new(sessionHash, matched.Id, matched.Label, cookieExpiry);
            PersistLocked();

            sessionToken = issuedSession;
            guestLabel = matched.Label;
            updatedSnapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(updatedSnapshot);
        return true;
    }

    /// <summary>Validates a guest session cookie, ensuring its invite still exists and has not expired.</summary>
    /// <param name="sessionToken">Raw session cookie value.</param>
    /// <param name="guest">The signed-in collaborator when valid.</param>
    /// <returns><see langword="true"/> when the session and its parent invite are valid.</returns>
    public bool TryValidateSession(string? sessionToken, [NotNullWhen(true)] out GuestSession? guest)
    {
        guest = null;
        if (string.IsNullOrWhiteSpace(sessionToken) || sessionToken.Length > MaxTokenChars)
        {
            return false;
        }

        var hash = HashToken(sessionToken.Trim());
        lock (_lock)
        {
            if (TryGetLiveSessionLocked(hash, _timeProvider.GetUtcNow()) is not { } session)
            {
                return false;
            }

            guest = new(session.InviteId, session.Label, session.SessionHash);
            return true;
        }
    }

    /// <summary>Checks whether the session with <paramref name="sessionHash"/> is still live, so open Blazor circuits end when it is revoked or expires.</summary>
    /// <param name="sessionHash">Session hash from <see cref="GuestSession.SessionHash"/>.</param>
    /// <returns><see langword="true"/> while the session and its invite are valid.</returns>
    public bool IsSessionActive(string? sessionHash)
    {
        if (string.IsNullOrWhiteSpace(sessionHash))
        {
            return false;
        }

        lock (_lock)
        {
            return TryGetLiveSessionLocked(sessionHash, _timeProvider.GetUtcNow()) is not null;
        }
    }

    /// <summary>Ends one browser session when its collaborator signs out, so a copied cookie stops working too.</summary>
    /// <param name="sessionToken">Raw session cookie value.</param>
    /// <returns><see langword="true"/> when a live session was removed.</returns>
    public bool EndSession(string? sessionToken)
    {
        if (string.IsNullOrWhiteSpace(sessionToken) || sessionToken.Length > MaxTokenChars)
        {
            return false;
        }

        var hash = HashToken(sessionToken.Trim());
        lock (_lock)
        {
            if (!_sessions.Remove(hash))
            {
                return false;
            }

            PersistLocked();
            return true;
        }
    }

    /// <summary>Revokes a collaborator invitation and immediately invalidates every session redeemed from it.</summary>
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
            PersistLocked();
            snapshot = SnapshotLocked();
        }

        _invitesSignal.OnNext(snapshot);
        return true;
    }

    /// <summary>Revokes every collaborator invitation and active guest session immediately.</summary>
    public void RevokeAll()
    {
        lock (_lock)
        {
            _invites.Clear();
            _sessions.Clear();
            PersistLocked();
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

    /// <summary>Projects a persisted entry to a public <see cref="InviteRecord"/>.</summary>
    /// <param name="entry">Persisted entry.</param>
    /// <returns>Public record.</returns>
    private static InviteRecord ToPublicRecord(PersistedInviteEntry entry) =>
        new(entry.Id, entry.Label, entry.CreatedAt, entry.ExpiresAt, entry.AccessCount, entry.LastUsedAt);

    /// <summary>Trims and defaults an invite label.</summary>
    /// <param name="label">Raw label.</param>
    /// <returns>Label of at most 60 characters.</returns>
    private static string CleanLabel(string? label)
    {
        const int maxLabelChars = 60;

        // Control characters are dropped so a label cannot break lines in the console audit log.
        var builder = new StringBuilder(label?.Length ?? 0);
        foreach (var ch in label ?? string.Empty)
        {
            _ = builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        var clean = builder.ToString().Trim();
        clean = clean.Length == 0 ? "collaborator" : clean;
        return clean.Length > maxLabelChars ? clean[..maxLabelChars] : clean;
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
        MemoryMarshal.AsBytes(text.AsSpan());

    /// <summary>Finds a stored invite matching <paramref name="candidateHash"/> that has not expired.</summary>
    /// <param name="candidateHash">Candidate SHA-256 hex digest.</param>
    /// <param name="now">Current UTC timestamp.</param>
    /// <returns>Matching invite or <see langword="null"/>.</returns>
    private PersistedInviteEntry? FindValidInviteLocked(string candidateHash, DateTimeOffset now)
    {
        PersistedInviteEntry? matched = null;
        foreach (var item in _invites.Values)
        {
            if (!FixedTimeEqualsHex(item.TokenHash, candidateHash))
            {
                continue;
            }

            matched = item;
            break;
        }

        if (matched is null)
        {
            return null;
        }

        return now >= matched.ExpiresAt ? null : matched;
    }

    /// <summary>Finds a session that is unexpired and whose invite still exists and is unexpired.</summary>
    /// <param name="sessionHash">Session hash.</param>
    /// <param name="now">Current time.</param>
    /// <returns>The live session, or <see langword="null"/>.</returns>
    private PersistedGuestSession? TryGetLiveSessionLocked(string sessionHash, DateTimeOffset now) =>
        _sessions.TryGetValue(sessionHash, out var session)
        && now < session.ExpiresAt
        && _invites.TryGetValue(session.InviteId, out var parent)
        && now < parent.ExpiresAt
            ? session
            : null;

    /// <summary>Removes every expired session.</summary>
    /// <param name="now">Current time.</param>
    private void RemoveExpiredSessionsLocked(DateTimeOffset now)
    {
        List<string>? expired = null;
        foreach (var pair in _sessions)
        {
            if (now >= pair.Value.ExpiresAt || !_invites.ContainsKey(pair.Value.InviteId))
            {
                (expired ??= []).Add(pair.Key);
            }
        }

        foreach (var key in expired ?? [])
        {
            _ = _sessions.Remove(key);
        }
    }

    /// <summary>Drops the oldest sessions of <paramref name="inviteId"/> so one more fits under <see cref="MaxSessionsPerInvite"/>.</summary>
    /// <param name="inviteId">Invite ID.</param>
    private void TrimSessionsForInviteLocked(string inviteId)
    {
        var owned = new List<PersistedGuestSession>();
        foreach (var session in _sessions.Values)
        {
            if (string.Equals(session.InviteId, inviteId, StringComparison.Ordinal))
            {
                owned.Add(session);
            }
        }

        if (owned.Count < MaxSessionsPerInvite)
        {
            return;
        }

        owned.Sort(static (a, b) => a.ExpiresAt.CompareTo(b.ExpiresAt));
        for (var i = 0; i <= owned.Count - MaxSessionsPerInvite; i++)
        {
            _ = _sessions.Remove(owned[i].SessionHash);
        }
    }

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
    /// <returns>Sorted invite list.</returns>
    private List<InviteRecord> SnapshotLocked()
    {
        var list = new List<InviteRecord>(_invites.Count);
        foreach (var entry in _invites.Values)
        {
            list.Add(ToPublicRecord(entry));
        }

        list.Sort(static (a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
        return list;
    }

    /// <summary>Loads persisted invite and session hashes from <see cref="_filePath"/> if configured and present.</summary>
    private void LoadFromDiskIfPresent()
    {
        if (_filePath is null || !File.Exists(_filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var store = JsonSerializer.Deserialize(json, InviteStoreJsonContext.Default.PersistedInviteStore);
            if (store is null)
            {
                return;
            }

            foreach (var invite in store.Invites)
            {
                // Invites saved before expiry became mandatory get the maximum lifetime from their creation time.
                _invites[invite.Id] = invite.ExpiresAt == default ? invite with { ExpiresAt = invite.CreatedAt.Add(MaxInviteLifetime) } : invite;
            }

            foreach (var session in store.Sessions)
            {
                _sessions[session.SessionHash] = session;
            }
        }
        catch (Exception ex) when (ex is JsonException or UnauthorizedAccessException or IOException)
        {
            // A damaged or unreadable file starts with no invites, which fails closed.
        }
    }

    /// <summary>Persists hashed invite and session tables atomically to <see cref="_filePath"/> when configured.</summary>
    private void PersistLocked()
    {
        if (_filePath is null)
        {
            return;
        }

        try
        {
            var payload = new PersistedInviteStore([.. _invites.Values], [.. _sessions.Values]);
            var json = JsonSerializer.Serialize(payload, InviteStoreJsonContext.Default.PersistedInviteStore);
            PrivateFileWriter.WriteAllText(_filePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep in-memory state working if the file cannot be written.
        }
    }
}
