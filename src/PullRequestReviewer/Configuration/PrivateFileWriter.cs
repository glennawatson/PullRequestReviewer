// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace PullRequestReviewer.Configuration;

/// <summary>Writes settings and invite files so only the current user can read them, with no window where they are exposed.</summary>
public static class PrivateFileWriter
{
    /// <summary>Owner read and write only.</summary>
    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Owner read, write and list only.</summary>
    private const UnixFileMode PrivateDirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Atomically replaces <paramref name="path"/> with <paramref name="contents"/>, creating the file and its folder as private.</summary>
    /// <param name="path">Destination file.</param>
    /// <param name="contents">UTF-8 text to write.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the write.</returns>
    public static async Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(contents);

        var tempPath = PrepareTempPath(path);
        await WriteNewFileAsync(tempPath, Encoding.UTF8.GetBytes(contents), cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, path, overwrite: true);
    }

    /// <summary>Synchronous form of <see cref="WriteAllTextAsync"/> for callers that hold a lock.</summary>
    /// <param name="path">Destination file.</param>
    /// <param name="contents">UTF-8 text to write.</param>
    public static void WriteAllText(string path, string contents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(contents);

        var tempPath = PrepareTempPath(path);
        using (var stream = new FileStream(tempPath, CreateOptions()))
        {
            stream.Write(Encoding.UTF8.GetBytes(contents));
        }

        File.Move(tempPath, path, overwrite: true);
    }

    /// <summary>Writes <paramref name="bytes"/> to a new private file.</summary>
    /// <param name="path">File to create.</param>
    /// <param name="bytes">Content.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the write.</returns>
    private static async Task WriteNewFileAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, CreateOptions());
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates the destination folder as private and returns a fresh temporary path beside <paramref name="path"/>.</summary>
    /// <param name="path">Destination file.</param>
    /// <returns>Temporary file path.</returns>
    private static string PrepareTempPath(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrWhiteSpace(directory) || Directory.Exists(directory))
        {
            return $"{path}.{Guid.NewGuid():N}.tmp";
        }

        if (!OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(directory, PrivateDirectoryMode);
        }

        // On Unix the folder already exists with private permissions, so this only creates it on Windows.
        _ = Directory.CreateDirectory(directory);

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        return tempPath;
    }

    /// <summary>Builds options that create a new file readable only by the current user.</summary>
    /// <returns>File stream options.</returns>
    private static FileStreamOptions CreateOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = PrivateFileMode;
        }

        return options;
    }
}
