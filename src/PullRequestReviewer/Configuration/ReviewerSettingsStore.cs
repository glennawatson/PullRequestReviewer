// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace PullRequestReviewer.Configuration;

/// <summary>Persists <see cref="ReviewerSettings"/> to disk and broadcasts updates as an <see cref="IObservable{T}"/>.</summary>
[DebuggerDisplay("ReviewerSettingsStore: {FilePath}")]
public sealed class ReviewerSettingsStore : IDisposable
{
    /// <summary>Serializes concurrent writes to disk.</summary>
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    /// <summary>Replays the current settings snapshot to subscribers.</summary>
    private readonly BehaviorSignal<ReviewerSettings> _changed;

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewerSettingsStore"/> class using the default user config path.</summary>
    public ReviewerSettingsStore()
        : this(seed: null, filePath: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReviewerSettingsStore"/> class.</summary>
    /// <param name="seed">Initial fallback settings when no file exists on disk.</param>
    /// <param name="filePath">Optional custom settings file path.</param>
    public ReviewerSettingsStore(ReviewerSettings? seed, string? filePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? GetDefaultSettingsPath() : Path.GetFullPath(filePath);
        var loaded = TryLoadFromDisk(FilePath) ?? seed ?? ReviewerSettings.Default;
        _changed = new(loaded);
    }

    /// <summary>Gets the settings file path on disk.</summary>
    public string FilePath { get; }

    /// <summary>Gets the current active settings snapshot.</summary>
    public ReviewerSettings Current => _changed.Value;

    /// <summary>Gets an observable stream that emits the current settings and every saved update.</summary>
    public IObservable<ReviewerSettings> Changed => _changed;

    /// <summary>Computes the cross-platform user config path for collaborator invite hashes.</summary>
    /// <returns>Absolute file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string GetDefaultInvitesPath() =>
        Path.Combine(GetDefaultConfigDirectory(), "invites.json");

    /// <summary>Saves <paramref name="settings"/> atomically to disk with owner-only Unix permissions and notifies subscribers.</summary>
    /// <param name="settings">Updated settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The persisted settings snapshot.</returns>
    /// <exception cref="ArgumentException">Thrown when a value is unsafe or invalid; nothing is written.</exception>
    public async Task<ReviewerSettings> SaveAsync(ReviewerSettings settings, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ReviewerSettingsValidator.Validate(settings);

        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var json = JsonSerializer.Serialize(settings, ReviewerSettingsJsonContext.Default.ReviewerSettings);
            await PrivateFileWriter.WriteAllTextAsync(FilePath, json, cancellationToken).ConfigureAwait(false);
            _changed.OnNext(settings);
            return settings;
        }
        finally
        {
            _ = _saveGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _changed.Dispose();
        _saveGate.Dispose();
    }

    /// <summary>Computes the user config directory: the roaming app data folder on Windows, <c>~/.config</c> elsewhere.</summary>
    /// <param name="isWindows">Whether the host is Windows.</param>
    /// <returns>Absolute directory path.</returns>
    internal static string GetConfigDirectory(bool isWindows)
    {
        var configRoot = isWindows
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

        return Path.Combine(configRoot, "pull-request-reviewer");
    }

    /// <summary>Computes the user config directory for this host.</summary>
    /// <returns>Absolute directory path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetDefaultConfigDirectory() => GetConfigDirectory(OperatingSystem.IsWindows());

    /// <summary>Computes the cross-platform user config path for settings.</summary>
    /// <returns>Absolute file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetDefaultSettingsPath() =>
        Path.Combine(GetDefaultConfigDirectory(), "settings.json");

    /// <summary>Loads existing settings from <paramref name="path"/> when present and valid.</summary>
    /// <param name="path">Settings file path.</param>
    /// <returns>Deserialized settings or <see langword="null"/>.</returns>
    private static ReviewerSettings? TryLoadFromDisk(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, ReviewerSettingsJsonContext.Default.ReviewerSettings);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable or damaged file falls back to the defaults rather than stopping the app.
            return null;
        }
    }
}
