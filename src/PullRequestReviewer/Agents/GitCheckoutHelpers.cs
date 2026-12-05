// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Agents;

/// <summary>Static helpers for checking out a pull request into an isolated temporary folder and cleaning it up afterwards.</summary>
public static class GitCheckoutHelpers
{
    /// <summary>Creates a temporary folder and checks out <paramref name="target"/> into it using <c>git</c> and <c>gh</c>.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="settings">Current reviewer settings.</param>
    /// <param name="target">Target pull request.</param>
    /// <param name="environment">Non-interactive Git/GitHub environment variables.</param>
    /// <param name="outputObserver">Optional observer receiving live checkout lines.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Full path to the checked-out temporary directory.</returns>
    /// <exception cref="InvalidOperationException">Thrown when cloning or checking out the pull request fails.</exception>
    public static async Task<string> CheckoutPullRequestAsync(
        IProcessRunner processRunner,
        ReviewerSettings settings,
        PullRequestTarget target,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);

        var tempDir = Path.Combine(
            Path.GetTempPath(),
            "pull-request-reviewer",
            string.Create(CultureInfo.InvariantCulture, $"{target.Owner}-{target.Repository}-pr{target.PullNumber}-{Guid.NewGuid():N}"));

        _ = Directory.CreateDirectory(tempDir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        try
        {
            await CloneRepositoryIntoAsync(processRunner, settings, target, tempDir, environment, outputObserver, cancellationToken).ConfigureAwait(false);
            await CheckoutPrBranchAsync(processRunner, target, tempDir, environment, outputObserver, cancellationToken).ConfigureAwait(false);
            return tempDir;
        }
        catch
        {
            DeleteDirectoryBestEffort(tempDir);
            throw;
        }
    }

    /// <summary>Deletes a temporary checkout folder while ignoring transient file locks.</summary>
    /// <param name="directoryPath">Directory to remove.</param>
    public static void DeleteDirectoryBestEffort(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            Directory.Delete(directoryPath, recursive: true);
        }
        catch (IOException)
        {
            // Ignore transient lock during process teardown.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore read-only pack files left by git on Windows.
        }
    }

    /// <summary>Clones the target repository from a mapped local folder when available, or via <c>gh repo clone</c>.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="settings">Current settings.</param>
    /// <param name="target">Pull request target.</param>
    /// <param name="destination">Temporary directory path.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="observer">Optional output observer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the clone step.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the clone command exits non-zero.</exception>
    private static async Task CloneRepositoryIntoAsync(
        IProcessRunner processRunner,
        ReviewerSettings settings,
        PullRequestTarget target,
        string destination,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? observer,
        CancellationToken cancellationToken)
    {
        var localSource = settings.TryResolveLocalCheckout(target.Owner, target.Repository);
        var cloneSpec = localSource is not null
            ? new ProcessSpec("git", ["clone", "--quiet", localSource, destination], Environment: environment)
            : new ProcessSpec("gh", ["repo", "clone", target.RepoSlug, destination], Environment: environment);

        var cloneResult = await processRunner.RunAsync(cloneSpec, observer, cancellationToken).ConfigureAwait(false);
        if (!cloneResult.Succeeded)
        {
            throw new InvalidOperationException($"Failed to clone {target.RepoSlug}: {cloneResult.StandardError.Trim()}");
        }
    }

    /// <summary>Checks out the pull request head commit inside <paramref name="workingDirectory"/> via <c>gh pr checkout</c>.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="target">Pull request target.</param>
    /// <param name="workingDirectory">Cloned repository directory.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="observer">Optional output observer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the checkout step.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>gh pr checkout</c> exits non-zero.</exception>
    private static async Task CheckoutPrBranchAsync(
        IProcessRunner processRunner,
        PullRequestTarget target,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? observer,
        CancellationToken cancellationToken)
    {
        var pullNumberText = target.PullNumber.ToString(CultureInfo.InvariantCulture);
        var checkoutSpec = new ProcessSpec(
            "gh",
            ["pr", "checkout", pullNumberText, "--repo", target.RepoSlug, "--force"],
            workingDirectory,
            environment);

        var checkoutResult = await processRunner.RunAsync(checkoutSpec, observer, cancellationToken).ConfigureAwait(false);
        if (!checkoutResult.Succeeded)
        {
            throw new InvalidOperationException($"Failed to check out {target.RepoSlug}#{pullNumberText}: {checkoutResult.StandardError.Trim()}");
        }
    }
}
