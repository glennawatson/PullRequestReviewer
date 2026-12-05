// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Configuration;

/// <summary>Verifies allow-list enforcement and pull request shorthand/URL parsing on <see cref="AllowedSourcePolicy"/>.</summary>
public sealed class AllowedSourcePolicyTests
{
    /// <summary>Sample allowed organisation login.</summary>
    private const string ReactiveUiOrg = "reactiveui";

    /// <summary>Verifies that configured organisations and personal accounts are permitted case-insensitively.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EnsureRepositoryAllowed_ConfiguredSources_AllowsCaseInsensitiveLogins()
    {
        var policy = new AllowedSourcePolicy(new ReviewerOptions { AllowedOrganisations = [ReactiveUiOrg], AllowedPersonalOwners = ["glennawatson"] });

        policy.EnsureRepositoryAllowed("ReactiveUI", "Primitives");
        policy.EnsureRepositoryAllowed("GlennAWatson", "HyperPDFLibrary");

        await Assert.That(policy.IsOwnerAllowed(ReactiveUiOrg)).IsTrue();
        await Assert.That(policy.IsOwnerAllowed("unconfigured-org")).IsFalse();
    }

    /// <summary>Verifies that an unconfigured repository owner throws <see cref="UnauthorizedRepositoryException"/>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EnsureRepositoryAllowed_UnlistedOwner_ThrowsUnauthorizedRepositoryException()
    {
        var policy = new AllowedSourcePolicy(new ReviewerOptions { AllowedOrganisations = [ReactiveUiOrg] });

        await Assert.That(() => policy.EnsureRepositoryAllowed("someone-else", "repo"))
            .Throws<UnauthorizedRepositoryException>();
    }

    /// <summary>Verifies that shorthand <c>owner/repo#42</c> and GitHub pull URLs parse accurately.</summary>
    /// <param name="rawInput">The user input string under test.</param>
    /// <param name="expectedOwner">Expected owner login.</param>
    /// <param name="expectedRepo">Expected repository name.</param>
    /// <param name="expectedPull">Expected pull request number.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("glennawatson/HyperPDFLibrary#42", "glennawatson", "HyperPDFLibrary", 42)]
    [Arguments("https://github.com/reactiveui/refit/pull/1805", ReactiveUiOrg, "refit", 1805)]
    public async Task TryParseInput_ValidPullReference_ExtractsOwnerRepoAndNumber(
        string rawInput,
        string expectedOwner,
        string expectedRepo,
        int expectedPull)
    {
        var parsedOk = AllowedSourcePolicy.TryParseInput(rawInput, out var parsed);

        await Assert.That(parsedOk).IsTrue();
        await Assert.That(parsed).IsNotNull();
        await Assert.That(parsed!.Owner).IsEqualTo(expectedOwner);
        await Assert.That(parsed.Repository).IsEqualTo(expectedRepo);
        await Assert.That(parsed.PullNumber).IsEqualTo(expectedPull);
    }
}
