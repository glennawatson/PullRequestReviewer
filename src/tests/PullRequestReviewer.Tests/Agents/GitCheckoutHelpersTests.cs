// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="GitCheckoutHelpers"/>.</summary>
[DebuggerDisplay("GitCheckoutHelpersTests")]
public sealed class GitCheckoutHelpersTests : IDisposable
{
    /// <summary>A valid commit SHA.</summary>
    private const string HeadSha = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>Pull request number the tests check out.</summary>
    private const int PullNumber = 9;

    /// <summary>Repository the tests check out.</summary>
    private const string Slug = "reactiveui/ReactiveUI";

    /// <summary>Folder for files the tests create.</summary>
    private readonly string _scratch = Directory.CreateTempSubdirectory("prr-git-").FullName;

    /// <summary>Gets the pull request the tests check out.</summary>
    private static PullRequestTarget Target => new("reactiveui", "ReactiveUI", PullNumber);

    /// <summary>Gets an empty environment.</summary>
    private static Dictionary<string, string?> NoEnvironment => [];

    /// <inheritdoc />
    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var folder in Directory.EnumerateDirectories(_scratch, "*", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Directory.Delete(_scratch, recursive: true);
    }

    /// <summary>Verifies a checkout borrows objects from a mapped local folder, removes planted agent configuration but keeps .git, writes the diff, and pins the commit.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Checkout_Success_CleansAndWritesDiff(CancellationToken cancellationToken)
    {
        var git = new ScriptedGit { Sha = HeadSha.ToUpperInvariant() };
        var settings = ReviewerSettings.Default with { LocalLocations = [new(Slug, _scratch)] };
        var lines = new List<string>();

        var checkout = await GitCheckoutHelpers.CheckoutPullRequestAsync(git.Runner, settings, Target, NoEnvironment, new LineObserver(lines), cancellationToken);
        try
        {
            await Assert.That(checkout.HeadSha).IsEqualTo(HeadSha);
            await Assert.That(git.CloneArguments).Contains("--reference-if-able");
            await Assert.That(Directory.Exists(Path.Combine(checkout.RepositoryDirectory, ".claude"))).IsFalse();
            await Assert.That(Directory.Exists(Path.Combine(checkout.RepositoryDirectory, ".git"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(checkout.RepositoryDirectory, ReviewPromptHelpers.DiffFileName))).IsTrue();
            await Assert.That(lines[^1]).Contains("Removed 1 ");
        }
        finally
        {
            GitCheckoutHelpers.DeleteDirectoryBestEffort(checkout.RootDirectory);
        }

        await Assert.That(Directory.Exists(checkout.RootDirectory)).IsFalse();
    }

    /// <summary>Verifies every failing step stops the checkout with a clear error and leaves no folder behind.</summary>
    /// <param name="failAt">Step that fails.</param>
    /// <param name="sha">Commit text Git prints.</param>
    /// <param name="plantDiff">Whether the pull request contains its own diff entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("clone", HeadSha, false)]
    [Arguments("checkout", HeadSha, false)]
    [Arguments("rev-parse", HeadSha, false)]
    [Arguments("", "abc", false)]
    [Arguments("", "z123456789abcdef0123456789abcdef01234567", false)]
    [Arguments("diff", HeadSha, false)]
    [Arguments("", HeadSha, true)]
    public async Task Checkout_FailingStep_Throws(string failAt, string sha, bool plantDiff, CancellationToken cancellationToken)
    {
        var git = new ScriptedGit { FailAt = failAt, Sha = sha, PlantDiff = plantDiff };

        await Assert.That(async () => await GitCheckoutHelpers.CheckoutPullRequestAsync(git.Runner, ReviewerSettings.Default, Target, NoEnvironment, null, cancellationToken))
            .Throws<InvalidOperationException>();
        await Assert.That(git.CloneArguments).DoesNotContain("--reference-if-able");
        await Assert.That(Directory.Exists(Path.GetDirectoryName(git.Destination))).IsFalse();
    }

    /// <summary>Verifies blank and missing folders are ignored, and a folder that cannot be deleted is left without an error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DeleteDirectoryBestEffort_IgnoresMissingAndLockedFolders()
    {
        GitCheckoutHelpers.DeleteDirectoryBestEffort(null);
        GitCheckoutHelpers.DeleteDirectoryBestEffort(Path.Combine(_scratch, "missing"));
        if ((!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) || Environment.UserName == "root")
        {
            Skip.Test("File modes only stop non-root users on Unix.");
            return;
        }

        var locked = Directory.CreateDirectory(Path.Combine(_scratch, "locked", "inner")).FullName;
        await File.WriteAllTextAsync(Path.Combine(locked, "pack"), "x");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        GitCheckoutHelpers.DeleteDirectoryBestEffort(Path.GetDirectoryName(locked));

        await Assert.That(File.Exists(Path.Combine(locked, "pack"))).IsTrue();
    }

    /// <summary>Verifies only I/O and access failures count as an ignorable delete failure.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsDeleteFailure_OnlyFileSystemErrors()
    {
        await Assert.That(GitCheckoutHelpers.IsDeleteFailure(new IOException())).IsTrue();
        await Assert.That(GitCheckoutHelpers.IsDeleteFailure(new UnauthorizedAccessException())).IsTrue();
        await Assert.That(GitCheckoutHelpers.IsDeleteFailure(new InvalidOperationException())).IsFalse();
    }

    /// <summary>Fake <c>gh</c> and <c>git</c> that fail at a chosen step.</summary>
    [DebuggerDisplay("ScriptedGit: FailAt={FailAt}")]
    private sealed class ScriptedGit
    {
        /// <summary>Initializes a new instance of the <see cref="ScriptedGit"/> class.</summary>
        public ScriptedGit() => Runner = new(Run, []);

        /// <summary>Gets the step that fails: clone, checkout, rev-parse or diff.</summary>
        public string FailAt { get; init; } = string.Empty;

        /// <summary>Gets the commit text <c>git rev-parse</c> prints.</summary>
        public string Sha { get; init; } = HeadSha;

        /// <summary>Gets a value indicating whether the pull request contains its own diff entry.</summary>
        public bool PlantDiff { get; init; }

        /// <summary>Gets the runner.</summary>
        public FakeProcessRunner Runner { get; }

        /// <summary>Gets the clone arguments.</summary>
        public IReadOnlyList<string> CloneArguments { get; private set; } = [];

        /// <summary>Gets the clone destination.</summary>
        public string Destination { get; private set; } = string.Empty;

        /// <summary>Handles one command.</summary>
        /// <param name="spec">Command.</param>
        /// <param name="observer">Output observer.</param>
        /// <returns>Result.</returns>
        private ProcessResult Run(ProcessSpec spec, IObserver<string>? observer)
        {
            var step = spec.Arguments[0] switch
            {
                "repo" => "clone",
                "pr" => spec.Arguments[1],
                _ => spec.Arguments[0],
            };
            if (step == "clone")
            {
                CloneArguments = spec.Arguments;
                Destination = spec.Arguments[3];
                _ = Directory.CreateDirectory(Path.Combine(Destination, ".git"));
                _ = Directory.CreateDirectory(Path.Combine(Destination, ".claude"));
                if (PlantDiff)
                {
                    _ = Directory.CreateDirectory(Path.Combine(Destination, ReviewPromptHelpers.DiffFileName));
                }
            }

            return step == FailAt
                ? new(1, string.Empty, $"{step} failed")
                : new(0, step == "rev-parse" ? Sha : "diff --git a/x b/x", string.Empty);
        }
    }

    /// <summary>Collects output lines.</summary>
    /// <param name="lines">Destination list.</param>
    [DebuggerDisplay("LineObserver")]
    private sealed class LineObserver(List<string> lines) : IObserver<string>
    {
        /// <inheritdoc />
        public void OnCompleted()
        {
        }

        /// <inheritdoc />
        public void OnError(Exception error)
        {
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void OnNext(string value) => lines.Add(value);
    }
}
