// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Configuration;

/// <summary>Thrown when a caller targets an owner or repository outside the configured allow-list.</summary>
public sealed class UnauthorizedRepositoryException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="UnauthorizedRepositoryException"/> class.</summary>
    public UnauthorizedRepositoryException()
        : base("The requested repository owner is not in the configured allow-list.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UnauthorizedRepositoryException"/> class.</summary>
    /// <param name="message">The failure description.</param>
    public UnauthorizedRepositoryException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UnauthorizedRepositoryException"/> class.</summary>
    /// <param name="message">The failure description.</param>
    /// <param name="innerException">The underlying exception.</param>
    public UnauthorizedRepositoryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
