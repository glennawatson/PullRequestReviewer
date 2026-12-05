// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Configuration;

/// <summary>Tests for <see cref="ReviewerSettingsStore"/> and <see cref="PrivateFileWriter"/>.</summary>
[DebuggerDisplay("ReviewerSettingsStoreTests")]
public sealed class ReviewerSettingsStoreTests : IDisposable
{
    /// <summary>Settings file name.</summary>
    private const string SettingsFileName = "settings.json";

    /// <summary>A chosen owner port.</summary>
    private const int SeedPort = 6001;

    /// <summary>Temporary folder for settings files.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("prr-store-").FullName;

    /// <summary>Gets a settings path inside a folder that does not exist yet.</summary>
    private string NestedPath => Path.Combine(_root, "nested", SettingsFileName);

    /// <inheritdoc />
    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Verifies saved settings are written privately, reloaded by a new store, and broadcast.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SaveAsync_WritesAndReloads(CancellationToken cancellationToken)
    {
        var settings = ReviewerSettings.Default with { AllowedOwners = ["reactiveui"] };
        ReviewerSettings? seen = null;
        using (var store = new ReviewerSettingsStore(seed: null, NestedPath))
        using (store.Changed.Subscribe(value => seen = value))
        {
            _ = await store.SaveAsync(settings, cancellationToken);
            await Assert.That(store.Current).IsEqualTo(settings);
        }

        using var reloaded = new ReviewerSettingsStore(seed: null, NestedPath);

        await Assert.That(seen).IsEqualTo(settings);
        await Assert.That(reloaded.Current.AllowedOwners).IsEquivalentTo(["reactiveui"]);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await Assert.That(File.GetUnixFileMode(NestedPath)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await Assert.That(File.GetUnixFileMode(Path.GetDirectoryName(NestedPath)!) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)).IsEqualTo(UnixFileMode.None);
    }

    /// <summary>Verifies invalid settings are refused and nothing is written.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SaveAsync_InvalidSettings_Throws(CancellationToken cancellationToken)
    {
        using var store = new ReviewerSettingsStore(ReviewerSettings.Default, NestedPath);

        await Assert.That(async () => await store.SaveAsync(ReviewerSettings.Default with { AllowedOwners = ["-rf"] }, cancellationToken)).Throws<ArgumentException>();
        await Assert.That(File.Exists(NestedPath)).IsFalse();
    }

    /// <summary>Verifies a damaged file falls back to the seed, and saving after dispose is refused while a second dispose is safe.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_DamagedFile_UsesSeed(CancellationToken cancellationToken)
    {
        var path = Path.Combine(_root, SettingsFileName);
        await File.WriteAllTextAsync(path, "{ not json", cancellationToken);
        var seed = ReviewerSettings.Default with { ListenPort = SeedPort };

        var store = new ReviewerSettingsStore(seed, path);
        await Assert.That(store.Current).IsEqualTo(seed);
        store.Dispose();
        store.Dispose();

        await Assert.That(async () => await store.SaveAsync(seed, cancellationToken)).Throws<ObjectDisposedException>();
    }

    /// <summary>Verifies an unreadable file falls back to the defaults instead of stopping the app.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_UnreadableFile_UsesDefaults(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Skip.Test("File modes only stop non-root users on Unix.");
            return;
        }

        var path = Path.Combine(_root, "locked.json");
        await File.WriteAllTextAsync(path, "{}", cancellationToken);
        File.SetUnixFileMode(path, UnixFileMode.None);

        using var store = new ReviewerSettingsStore(seed: null, path);

        await Assert.That(store.Current).IsEqualTo(ReviewerSettings.Default);
    }

    /// <summary>Verifies a file that fails to read part-way falls back to the defaults.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Load_ReadError_UsesDefaults()
    {
        // Reading /proc/self/mem from the start fails with an I/O error on Linux.
        if (!OperatingSystem.IsLinux())
        {
            Skip.Test("Needs Linux /proc.");
        }

        using var store = new ReviewerSettingsStore(seed: null, "/proc/self/mem");

        await Assert.That(store.Current).IsEqualTo(ReviewerSettings.Default);
    }

    /// <summary>Verifies the config folder is under the roaming app data on Windows and ~/.config elsewhere.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetConfigDirectory_PerPlatform()
    {
        var unix = ReviewerSettingsStore.GetConfigDirectory(isWindows: false);
        var windows = ReviewerSettingsStore.GetConfigDirectory(isWindows: true);

        await Assert.That(unix).EndsWith(Path.Combine(".config", "pull-request-reviewer"));
        await Assert.That(windows).EndsWith("pull-request-reviewer");
        await Assert.That(ReviewerSettingsStore.GetDefaultInvitesPath()).EndsWith("invites.json");

        // Only reads the owner's settings file; nothing is written.
        using var store = new ReviewerSettingsStore();
        await Assert.That(store.FilePath).EndsWith(SettingsFileName);
    }
}
