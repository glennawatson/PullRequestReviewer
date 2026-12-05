// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Security;

/// <summary>Represents a live remote access session established by an <see cref="IRemoteAccessProvider"/>.</summary>
public interface IRemoteAccessSession : IAsyncDisposable
{
    /// <summary>Gets an observable sequence emitting the discovered public HTTPS URL when negotiated.</summary>
    IObservable<string?> PublicUrls { get; }

    /// <summary>Gets a task that completes with an exit or status code if the underlying tunnel terminates.</summary>
    Task<int> Completion { get; }

    /// <summary>Stops the active remote tunnel session cleanly.</summary>
    /// <param name="cancellationToken">Bounds teardown wait time.</param>
    /// <returns>A task representing teardown completion.</returns>
    Task StopAsync(CancellationToken cancellationToken);
}
