// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Agents;

/// <summary>Thrown when a collaborator has reached a review limit.</summary>
public sealed class ReviewLimitException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="ReviewLimitException"/> class.</summary>
    public ReviewLimitException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReviewLimitException"/> class.</summary>
    /// <param name="message">Message shown to the collaborator.</param>
    public ReviewLimitException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReviewLimitException"/> class.</summary>
    /// <param name="message">Message shown to the collaborator.</param>
    /// <param name="innerException">Inner exception.</param>
    public ReviewLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
