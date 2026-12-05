// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Review;

/// <summary>Represents the lifecycle stage of a pull request review job.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewStage>))]
public enum ReviewStage
{
    /// <summary>Waiting in the local concurrency queue.</summary>
    Queued = 0,

    /// <summary>Validating allow-list policy and fetching pull request metadata.</summary>
    Validating = 1,

    /// <summary>Preparing the local scratch folder and dependency manifest.</summary>
    PreparingScratch = 2,

    /// <summary>Running the local CLI coding agent to inspect the diff and download scratch dependencies.</summary>
    DraftingReview = 3,

    /// <summary>Checking the drafted review and scratch artifacts for accuracy before publishing.</summary>
    VerifyingReview = 4,

    /// <summary>Waiting for the local PC owner to approve publishing to GitHub.</summary>
    AwaitingApproval = 5,

    /// <summary>Submitting the verified review to GitHub with <c>gh pr review</c> and confirming delivery.</summary>
    PublishingReview = 6,

    /// <summary>Review verified and published to GitHub.</summary>
    Completed = 7,

    /// <summary>Job failed validation, verification or execution.</summary>
    Failed = 8,

    /// <summary>Job was cancelled before completion.</summary>
    Canceled = 9,
}
