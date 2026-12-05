// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PullRequestReviewer.Http;
using ReactiveUI.Primitives.Signals;

namespace PullRequestReviewer.Configuration;

/// <summary>
/// Persists and hot-reloads <see cref="ReviewerOptions"/> edited from the local Admin UI,
/// notifying subscribers through a <see cref="ReactiveUI.Primitives"/> <see cref="BehaviorSignal{T}"/>.
/// </summary>
[DebuggerDisplay("ReviewerSettingsStore: File={SettingsFilePath}")]
public sealed class ReviewerSettingsStore : IDisposable
{
    /// <summary>Current configuration signal.</summary>
    private readonly BehaviorSignal<ReviewerOptions> _current;

    /// <summary>Current derived allow-list policy.</summary>
    private readonly BehaviorSignal<AllowedSourcePolicy> _policy;

    /// <summary>Serializes saves and updates.</summary>
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    /// <summary>Atomic disposal guard.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="ReviewerSettingsStore"/> class.</summary>
    /// <param name="initialOptions">Fallback initial options when no persisted file exists yet.</param>
    /// <param name="settingsFilePath">Optional explicit file path; defaults to the user's local app config folder.</param>
    public ReviewerSettingsStore(ReviewerOptions initialOptions, string? settingsFilePath)
    {
        ArgumentNullException.ThrowIfNull(initialOptions);

        SettingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? GetDefaultSettingsFilePath()
            : Path.GetFullPath(settingsFilePath);

        var loaded = TryLoadExisting(SettingsFilePath) ?? initialOptions;
        _current = new(loaded);
        _policy = new(new AllowedSourcePolicy(loaded));
    }

    /// <summary>Gets the path where admin configuration changes are persisted.</summary>
    public string SettingsFilePath { get; }

    /// <summary>Gets the live stream of <see cref="ReviewerOptions"/> snapshots.</summary>
    public IObservable<ReviewerOptions> OptionsStream => _current;

    /// <summary>Gets the live stream of <see cref="AllowedSourcePolicy"/> snapshots.</summary>
    public IObservable<AllowedSourcePolicy> PolicyStream => _policy;

    /// <summary>Gets the active <see cref="ReviewerOptions"/> snapshot.</summary>
    public ReviewerOptions CurrentOptions => _current.Value;

    /// <summary>Gets the active <see cref="AllowedSourcePolicy"/> snapshot.</summary>
    public AllowedSourcePolicy CurrentPolicy => _policy.Value;

    /// <summary>Resolves the default cross-platform owner settings file path.</summary>
    /// <returns>The full settings JSON path.</returns>
    public static string GetDefaultSettingsFilePath()
    {
        var baseFolder = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseFolder, "pull-request-reviewer", "owner-settings.json");
    }

    /// <summary>Validates, activates and persists updated <see cref="ReviewerOptions"/> from the Admin UI.</summary>
    /// <param name="updatedOptions">The new options snapshot.</param>
    /// <param name="cancellationToken">Cancels file persistence.</param>
    /// <returns>The validated and saved options.</returns>
    public async Task<ReviewerOptions> UpdateAndSaveAsync(
        ReviewerOptions updatedOptions,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(updatedOptions);

        var validatedPolicy = new AllowedSourcePolicy(updatedOptions);

        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                _ = Directory.CreateDirectory(directory);
                RestrictDirectoryUnixPermissions(directory);
            }

            var json = JsonSerializer.Serialize(updatedOptions, ReviewerHttpJsonContext.Default.ReviewerOptions);
            await File.WriteAllTextAsync(SettingsFilePath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            RestrictFileUnixPermissions(SettingsFilePath);

            _policy.OnNext(validatedPolicy);
            _current.OnNext(updatedOptions);
            return updatedOptions;
        }
        finally
        {
            _ = _saveGate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _current.Dispose();
        _policy.Dispose();
        _saveGate.Dispose();
    }

    /// <summary>Loads persisted options if the file exists and parses cleanly.</summary>
    /// <param name="path">Input path value.</param>
    /// <returns>Computed result value.</returns>
    private static ReviewerOptions? TryLoadExisting(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize(json, ReviewerHttpJsonContext.Default.ReviewerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Sets <c>0700</c> directory permissions on non-Windows hosts.</summary>
    /// <param name="directoryPath">Input directory path value.</param>
    private static void RestrictDirectoryUnixPermissions(string directoryPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                directoryPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Sets <c>0600</c> file permissions on non-Windows hosts so secrets stay owner-readable only.</summary>
    /// <param name="filePath">Input file path value.</param>
    private static void RestrictFileUnixPermissions(string filePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
