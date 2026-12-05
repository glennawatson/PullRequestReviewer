// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for the files the app keeps: settings and invites, read back in any state they could be left in.</summary>
[DebuggerDisplay("PersistenceFuzzTests")]
public sealed class PersistenceFuzzTests
{
    /// <summary>Cases tried; each writes a few small files.</summary>
    private const long Cases = 120;

    /// <summary>Name of the file under test inside each case folder.</summary>
    private const string FileName = "state.json";

    /// <summary>What is at the file path when the app starts.</summary>
    private enum FileShape
    {
        /// <summary>No file at all.</summary>
        Missing = 0,

        /// <summary>Any text.</summary>
        Text = 1,

        /// <summary>The JSON literal <c>null</c>.</summary>
        JsonNull = 2,

        /// <summary>A file the app wrote, cut short.</summary>
        Truncated = 3,

        /// <summary>A file the app wrote, whole.</summary>
        Whole = 4,

        /// <summary>A folder in place of the file, so nothing can be written there.</summary>
        Folder = 5,

        /// <summary>A file this user cannot read, on Linux and macOS.</summary>
        Unreadable = 6,
    }

    /// <summary>Verifies settings load from any file without throwing: a whole file is used, anything else falls back to the seed.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task SettingsStore_AnyFile_LoadsOrFallsBack(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Enum<FileShape>(), FuzzInputs.Text, Gen.Int[0, int.MaxValue]).SampleAsync(
            async (generated, text, cut) =>
            {
                var shape = Effective(generated);
                var folder = Directory.CreateTempSubdirectory("prr-settings-file-").FullName;
                try
                {
                    var path = Path.Combine(folder, FileName);
                    var saved = ReviewerSettings.Default with { AllowedOwners = ["reactiveui"] };
                    var whole = await WriteSettingsAsync(Path.Combine(folder, "whole.json"), saved, cancellationToken);
                    await PlaceAsync(path, shape, text, whole, cut, cancellationToken);
                    var seed = ReviewerSettings.Default with { AllowedOwners = ["seed-owner"] };
                    var store = new ReviewerSettingsStore(seed, path);
                    var expected = shape == FileShape.Whole ? saved : seed;
                    var loaded = store.Current;
                    store.Dispose();
                    store.Dispose();
                    return shape == FileShape.Truncated || EqualOwners(loaded, expected);
                }
                finally
                {
                    Unlock(folder);
                    Directory.Delete(folder, recursive: true);
                }
            },
            iter: Cases,
            threads: 1);

    /// <summary>
    /// Verifies the invite gate starts from any invite file without throwing, starts with no invites unless the file is
    /// whole, and keeps working in memory when the file cannot be written.
    /// </summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task InviteGate_AnyFile_FailsClosedAndKeepsWorking(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Enum<FileShape>(), FuzzInputs.Text, Gen.Int[0, int.MaxValue]).SampleAsync(
            async (generated, text, cut) =>
            {
                var shape = Effective(generated);
                var folder = Directory.CreateTempSubdirectory("prr-invite-file-").FullName;
                try
                {
                    var path = Path.Combine(folder, FileName);
                    var whole = await WriteInvitesAsync(Path.Combine(folder, "whole.json"), cancellationToken);
                    await PlaceAsync(path, shape, text, whole, cut, cancellationToken);
                    using var gate = new InviteGate(TimeProvider.System, path);
                    var loadedOne = gate.CurrentInvites.Count == 1;
                    var (_, token) = gate.MintInvite("alice", lifetime: null);
                    var redeemed = gate.TryRedeemInvite(token, out _, out _);
                    return redeemed && (shape == FileShape.Whole ? loadedOne : gate.CurrentInvites.Count == 1 || shape == FileShape.Truncated);
                }
                finally
                {
                    Unlock(folder);
                    Directory.Delete(folder, recursive: true);
                }
            },
            iter: Cases,
            threads: 1);

    /// <summary>Gets the shape the file really has: Windows cannot take read access away from its owner here, so an unreadable file is a whole one.</summary>
    /// <param name="shape">Generated shape.</param>
    /// <returns>The shape on this operating system.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static FileShape Effective(FileShape shape) => shape == FileShape.Unreadable && OperatingSystem.IsWindows() ? FileShape.Whole : shape;

    /// <summary>Saves settings the way the app does and returns the file text.</summary>
    /// <param name="path">File to write.</param>
    /// <param name="settings">Settings to save.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved text.</returns>
    private static async Task<string> WriteSettingsAsync(string path, ReviewerSettings settings, CancellationToken cancellationToken)
    {
        using (var store = new ReviewerSettingsStore(ReviewerSettings.Default, path))
        {
            _ = await store.SaveAsync(settings, cancellationToken);
        }

        return await File.ReadAllTextAsync(path, cancellationToken);
    }

    /// <summary>Writes an invite file holding one invite, the way the app does, and returns its text.</summary>
    /// <param name="path">File to write.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved text.</returns>
    private static async Task<string> WriteInvitesAsync(string path, CancellationToken cancellationToken)
    {
        using (var gate = new InviteGate(TimeProvider.System, path))
        {
            _ = gate.MintInvite("bob", lifetime: null);
        }

        return await File.ReadAllTextAsync(path, cancellationToken);
    }

    /// <summary>Puts the generated shape at <paramref name="path"/>.</summary>
    /// <param name="path">File path under test.</param>
    /// <param name="shape">What to put there.</param>
    /// <param name="text">Any text.</param>
    /// <param name="whole">A whole file the app wrote.</param>
    /// <param name="cut">Where to cut the whole file short.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the path is in place.</returns>
    private static async Task PlaceAsync(string path, FileShape shape, string text, string whole, int cut, CancellationToken cancellationToken)
    {
        switch (shape)
        {
            case FileShape.Missing:
            {
                return;
            }

            case FileShape.Folder:
            {
                _ = Directory.CreateDirectory(path);
                return;
            }

            case FileShape.Unreadable:
            {
                await File.WriteAllTextAsync(path, whole, cancellationToken);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, UnixFileMode.None);
                }

                return;
            }

            default:
            {
                var content = shape switch
                {
                    FileShape.Text => text,
                    FileShape.JsonNull => "null",
                    FileShape.Truncated => whole[..(cut % whole.Length)],
                    _ => whole,
                };
                await File.WriteAllTextAsync(path, content, cancellationToken);
                return;
            }
        }
    }

    /// <summary>Gives the owner back read and write access to everything in <paramref name="folder"/>, so it can be deleted.</summary>
    /// <param name="folder">Case folder.</param>
    private static void Unlock(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>Compares the allowed owners, which tell the saved settings from the seed.</summary>
    /// <param name="loaded">Loaded settings.</param>
    /// <param name="expected">Expected settings.</param>
    /// <returns><see langword="true"/> when the owners match.</returns>
    private static bool EqualOwners(ReviewerSettings loaded, ReviewerSettings expected) =>
        loaded.AllowedOwners.Count == expected.AllowedOwners.Count && loaded.AllowedOwners[0] == expected.AllowedOwners[0];
}
