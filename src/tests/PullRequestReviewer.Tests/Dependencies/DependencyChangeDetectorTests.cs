// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Dependencies;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Tests.Dependencies;

/// <summary>Verifies unified diff parsing for NuGet, npm and GitHub Actions updates in <see cref="DependencyChangeDetector"/>.</summary>
public sealed class DependencyChangeDetectorTests
{
    /// <summary>Sample pull request number.</summary>
    private const int SamplePrNumber = 19;

    /// <summary>Expected dependency transition count.</summary>
    private const int ExpectedChangeCount = 3;

    /// <summary>GitHub diff file status value.</summary>
    private const string ModifiedStatus = "modified";

    /// <summary>Verifies that Central Package Management, npm and workflow updates are extracted with old and new versions.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Analyze_CpmNpmAndWorkflowPatches_ExtractsExpectedDependencyTransitions()
    {
        var pullRequest = new GitHubPullRequestDetail { Number = SamplePrNumber, Title = "build(deps): bump Refit and vite", Labels = [new GitHubLabel { Name = "dependencies" }] };

        GitHubPullRequestFile[] files =
        [
            new()
            {
                FileName = "src/Directory.Packages.props",
                Status = ModifiedStatus,
                Patch = """
                    @@ -10,1 +10,1 @@
                    -    <PackageVersion Include="Refit" Version="17.0.0" />
                    +    <PackageVersion Include="Refit" Version="17.1.0" />
                    """,
            },
            new()
            {
                FileName = "web/package.json",
                Status = ModifiedStatus,
                Patch = """
                    @@ -5,1 +5,1 @@
                    -    "vite": "^6.1.0"
                    +    "vite": "^6.2.0"
                    """,
            },
            new()
            {
                FileName = ".github/workflows/ci.yml",
                Status = ModifiedStatus,
                Patch = """
                    @@ -12,1 +12,1 @@
                    -      uses: actions/checkout@v6
                    +      uses: actions/checkout@v7
                    """,
            },
        ];

        var summary = DependencyChangeDetector.Analyze(pullRequest, files);

        await Assert.That(summary.IsDependencyUpdate).IsTrue();
        await Assert.That(summary.Changes.Count).IsEqualTo(ExpectedChangeCount);
        await Assert.That(summary.Changes[0].Name).IsEqualTo("Refit");
        await Assert.That(summary.Changes[0].PreviousVersion).IsEqualTo("17.0.0");
        await Assert.That(summary.Changes[0].NewVersion).IsEqualTo("17.1.0");
        await Assert.That(summary.Changes[1].Ecosystem).IsEqualTo(DependencyEcosystem.Npm);
        await Assert.That(summary.Changes[2].Ecosystem).IsEqualTo(DependencyEcosystem.GitHubActions);
    }
}
