// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="ReviewRun"/> and <see cref="ReviewRequester"/>.</summary>
[DebuggerDisplay("ReviewRunTests")]
public sealed class ReviewRunTests
{
    /// <summary>Repository owner.</summary>
    private const string Owner = "reactiveui";

    /// <summary>Repository name.</summary>
    private const string Repo = "ReactiveUI";

    /// <summary>Pull request number.</summary>
    private const int PullNumber = 42;

    /// <summary>Exception message.</summary>
    private const string LimitMessage = "limit";

    /// <summary>Length of guidance far over the cap.</summary>
    private const int HugeGuidanceChars = 10_000;

    /// <summary>Most the guidance may add: the 4,000-character cap plus the heading and line breaks.</summary>
    private const int MaxGuidanceGrowth = 4_100;

    /// <summary>Gets a pull request target.</summary>
    private static PullRequestTarget Target => new(Owner, Repo, PullNumber);

    /// <summary>Verifies a run is active while queued or running, and not after it finishes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsActive_FollowsStatus()
    {
        using var run = new ReviewRun("run1", Target, AgentKind.Codex, ReviewRequester.Owner, DateTimeOffset.UnixEpoch);

        await Assert.That(run.IsActive).IsTrue();
        run.MarkRunning();
        await Assert.That(run.IsActive).IsTrue();
        run.MarkFinished(ReviewRunStatus.Completed, DateTimeOffset.UnixEpoch);
        await Assert.That(run.IsActive).IsFalse();
        await Assert.That(run.IsGuestRun).IsFalse();
    }

    /// <summary>Verifies disposing twice, and cancelling after disposal, is safe.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Dispose_Twice_IsSafe()
    {
        var run = new ReviewRun("run2", Target, AgentKind.Codex, ReviewRequester.Owner, DateTimeOffset.UnixEpoch);

        run.Dispose();

        await Assert.That(run.Dispose).ThrowsNothing();
        await Assert.That(run.Cancel).ThrowsNothing();
    }

    /// <summary>Verifies a guest with a blank label is named "collaborator" and only sees their own runs.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Guest_BlankLabel_UsesCollaboratorAndOwnsOnlyOwnRuns()
    {
        var guest = ReviewRequester.Guest("abc", "   ");
        using var own = new ReviewRun("run3", Target, AgentKind.Codex, guest, DateTimeOffset.UnixEpoch);
        using var other = new ReviewRun("run4", Target, AgentKind.Codex, ReviewRequester.Guest("xyz", " bob "), DateTimeOffset.UnixEpoch);

        await Assert.That(guest.Label).IsEqualTo("collaborator");
        await Assert.That(other.TriggeredBy).IsEqualTo("bob");
        await Assert.That(guest.CanAccess(own)).IsTrue();
        await Assert.That(guest.CanAccess(other)).IsFalse();
        await Assert.That(ReviewRequester.Owner.CanAccess(other)).IsTrue();
    }

    /// <summary>Verifies every <see cref="ReviewLimitException"/> constructor keeps its message and cause.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReviewLimitException_Constructors_KeepMessageAndCause()
    {
        var cause = new TimeoutException("slow");

        await Assert.That(new ReviewLimitException().Message).IsNotEmpty();
        await Assert.That(new ReviewLimitException(LimitMessage).Message).IsEqualTo(LimitMessage);
        await Assert.That(new ReviewLimitException(LimitMessage, cause).InnerException).IsSameReferenceAs(cause);
    }

    /// <summary>Verifies the owner's guidance is added after the fixed prompt, trimmed and capped, and blank guidance adds nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildReviewPrompt_OwnerGuidance_IsAppendedAndCapped()
    {
        var plain = ReviewPromptHelpers.BuildReviewPrompt(Owner, Repo, PullNumber);
        var guided = ReviewPromptHelpers.BuildReviewPrompt(Owner, Repo, PullNumber, "  Focus on threading.  ");
        var huge = ReviewPromptHelpers.BuildReviewPrompt(Owner, Repo, PullNumber, new('x', HugeGuidanceChars));

        await Assert.That(ReviewPromptHelpers.BuildReviewPrompt(Owner, Repo, PullNumber, "  ")).IsEqualTo(plain);
        await Assert.That(guided).StartsWith(plain);
        await Assert.That(guided).EndsWith("Focus on threading.");
        await Assert.That(huge.Length - plain.Length).IsLessThan(MaxGuidanceGrowth);
    }

    /// <summary>Verifies the argument guard keeps safe options and refuses locked or "--dangerously" ones, including assigned forms.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AgentArgumentGuard_RequireSafe_FiltersOptions()
    {
        await Assert.That(AgentArgumentGuard.RequireSafe(["--verbose", " ", "--json"], [])).IsEquivalentTo(["--verbose", "--json"]);
        await Assert.That(static () => AgentArgumentGuard.RequireSafe(["--sandbox=danger-full-access"], ["--sandbox"])).Throws<ArgumentException>();
        await Assert.That(static () => AgentArgumentGuard.RequireSafe(["--Dangerously-anything"], [])).Throws<ArgumentException>();
    }
}
