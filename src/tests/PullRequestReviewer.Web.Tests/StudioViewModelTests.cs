// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Client.Services;
using PullRequestReviewer.Client.ViewModels;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Web.Tests;

/// <summary>Verifies <see cref="FragmentCredentialExtractor"/> and <see cref="StudioViewModel"/> workflows over Refit.</summary>
public sealed class StudioViewModelTests
{
    /// <summary>Sample pull request number entered in quick search.</summary>
    private const int SampleDirectPrNumber = 77;

    /// <summary>Verifies that <see cref="FragmentCredentialExtractor.Extract"/> strips secrets from URL fragments.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Extract_InviteAndOwnerFragments_ReturnsTokensAndScrubsUri()
    {
        var parsed = FragmentCredentialExtractor.Extract(
            "https://demo.trycloudflare.com/#invite=prr_abc123&owner=pro_xyz987");

        await Assert.That(parsed.InviteToken).IsEqualTo("prr_abc123");
        await Assert.That(parsed.OwnerToken).IsEqualTo("pro_xyz987");
        await Assert.That(parsed.CleanedUri).IsEqualTo("https://demo.trycloudflare.com/");
    }

    /// <summary>Verifies that <see cref="StudioViewModel"/> unlocks Admin Mode, updates settings, shares an invite and detects direct PR queries.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InitializeAndAdminShare_OwnerFragmentUnlock_ConfiguresPathsMintsInviteAndParsesDirectPr(
        CancellationToken cancellationToken)
    {
        var fakeApi = new FakeReviewerUiApi();
        using var vm = new StudioViewModel(fakeApi);
        string? scrubbedUrl = null;

        await vm.InitializeAsync(
            "http://127.0.0.1:5179/#owner=pro_local_secret",
            cleaned => scrubbedUrl = cleaned,
            cancellationToken).ConfigureAwait(false);

        await Assert.That(scrubbedUrl).IsEqualTo("http://127.0.0.1:5179/");
        await Assert.That(vm.IsOwner).IsTrue();
        await Assert.That(vm.Admin.Dashboard).IsNotNull();

        vm.Admin.NewOrganisationInput = "reactiveui";
        vm.Admin.AddOrganisation();
        vm.Admin.NewMappingTarget = "glennawatson";
        vm.Admin.NewMappingLocalPath = "/home/dev/source/glennawatson";
        vm.Admin.AddLocalMapping();
        await vm.Admin.SaveSettingsAsync(cancellationToken).ConfigureAwait(false);

        await Assert.That(fakeApi.SavedOptions).IsNotNull();
        await Assert.That(fakeApi.SavedOptions!.AllowedOrganisations).Contains("reactiveui");
        await Assert.That(fakeApi.SavedOptions.LocalRepositoryLocations.Count).IsEqualTo(1);

        vm.Admin.ShareProvider = TunnelProviderKind.External;
        vm.Admin.SharePublicBaseUrl = "https://my-static.ngrok-free.dev";
        vm.Admin.ShareGuestLabel = "reviewer-bob";
        await vm.Admin.ShareServiceAsync(cancellationToken).ConfigureAwait(false);

        await Assert.That(vm.Admin.LatestShareResult).IsNotNull();
        await Assert.That(vm.Admin.LatestShareResult!.ShareableFragmentUrl).Contains("#invite=prr_");

        vm.Reviews.SearchQuery = "glennawatson/HyperPDFLibrary#77";
        await Assert.That(vm.Reviews.DirectPullRequestMatch).IsNotNull();
        await Assert.That(vm.Reviews.DirectPullRequestMatch!.PullNumber).IsEqualTo(SampleDirectPrNumber);
    }
}
