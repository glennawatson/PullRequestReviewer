// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Configuration;

/// <summary>Tests for <see cref="ReviewerSettings"/>.</summary>
[DebuggerDisplay("ReviewerSettingsTests")]
public sealed class ReviewerSettingsTests : IDisposable
{
    /// <summary>GitHub owner used in the tests.</summary>
    private const string Owner = "reactiveui";

    /// <summary>Repository used in the tests.</summary>
    private const string Repo = "ReactiveUI";

    /// <summary>A chosen owner port.</summary>
    private const int OwnerPort = 7000;

    /// <summary>Temporary folder holding checkouts.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("prr-settings-").FullName;

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Verifies default ports are used when none are set, and the collaborator port moves when it would clash.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EffectivePorts_DefaultsAndClash()
    {
        await Assert.That(ReviewerSettings.Default.EffectiveListenPort).IsEqualTo(ReviewerSettings.DefaultListenPort);
        await Assert.That(ReviewerSettings.Default.EffectiveGuestListenPort).IsEqualTo(ReviewerSettings.DefaultGuestListenPort);

        var custom = ReviewerSettings.Default with { ListenPort = OwnerPort, GuestListenPort = OwnerPort };
        await Assert.That(custom.EffectiveListenPort).IsEqualTo(OwnerPort);
        await Assert.That(custom.EffectiveGuestListenPort).IsEqualTo(OwnerPort + 1);

        var zero = ReviewerSettings.Default with { ListenPort = 0 };
        await Assert.That(zero.EffectiveListenPort).IsEqualTo(ReviewerSettings.DefaultListenPort);
    }

    /// <summary>Verifies owners and single repositories are matched without case, and blanks never match.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsRepositoryAllowed_OwnersAndSingleRepositories()
    {
        var settings = ReviewerSettings.Default with { AllowedOwners = [null!, " ReactiveUI "], AllowedRepositories = [null!, "glennawatson/PullRequestReviewer"] };

        await Assert.That(settings.IsOwnerAllowed(Owner)).IsTrue();
        await Assert.That(settings.IsOwnerAllowed("  ")).IsFalse();
        await Assert.That(settings.IsOwnerAllowed("other")).IsFalse();
        await Assert.That(settings.IsRepositoryAllowed(Owner, "anything")).IsTrue();
        await Assert.That(settings.IsRepositoryAllowed(" GlennAWatson ", " pullrequestreviewer ")).IsTrue();
        await Assert.That(settings.IsRepositoryAllowed("glennawatson", "other")).IsFalse();
        await Assert.That(settings.IsRepositoryAllowed(null, Repo)).IsFalse();
        await Assert.That(settings.IsRepositoryAllowed("glennawatson", " ")).IsFalse();
        await Assert.That(ReviewerSettings.Default.RepositoryAllowList).IsEmpty();
    }

    /// <summary>Verifies an exact owner/repo folder wins, and an owner folder finds the repository inside it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryResolveLocalCheckout_ExactThenOwnerFolder()
    {
        var exact = Directory.CreateDirectory(Path.Combine(_root, "exact")).FullName;
        var ownerRoot = Directory.CreateDirectory(Path.Combine(_root, "owner")).FullName;
        var inOwner = Directory.CreateDirectory(Path.Combine(ownerRoot, "Other")).FullName;
        var settings = ReviewerSettings.Default with
        {
            LocalLocations =
            [
                new(null!, exact),
                new("someone/else", exact),
                new($"{Owner}/{Repo}", "  "),
                new($"{Owner}/{Repo}", Path.Combine(_root, "missing")),
                new($"{Owner}/{Repo}", exact),
                new("nobody", ownerRoot),
                new(Owner, " "),
                new(Owner, $"{ownerRoot}{Path.DirectorySeparatorChar}"),
            ],
        };

        await Assert.That(settings.TryResolveLocalCheckout(Owner, Repo)).IsEqualTo(exact);
        await Assert.That(settings.TryResolveLocalCheckout($" {Owner} ", "Other")).IsEqualTo(inOwner);
        await Assert.That(settings.TryResolveLocalCheckout(Owner, "Missing")).IsNull();
        await Assert.That(settings.TryResolveLocalCheckout(null!, Repo)).IsNull();
        await Assert.That(settings.TryResolveLocalCheckout(Owner, null!)).IsNull();
        await Assert.That(settings.TryResolveLocalCheckout(Owner, "..")).IsNull();
    }

    /// <summary>Verifies an owner folder written without a trailing separator still finds the repository.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryResolveLocalCheckout_OwnerFolderWithoutSeparator()
    {
        var inOwner = Directory.CreateDirectory(Path.Combine(_root, Repo)).FullName;
        var settings = ReviewerSettings.Default with { LocalLocations = [new(Owner, _root)] };

        await Assert.That(settings.TryResolveLocalCheckout(Owner, Repo)).IsEqualTo(inOwner);
    }
}
