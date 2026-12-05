// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Web;

/// <summary>Source-generated startup log messages for the Native AOT Minimal API host.</summary>
internal static partial class StartupLog
{
    /// <summary>Logs the loopback owner and guest endpoints when Kestrel finishes binding.</summary>
    /// <param name="logger">Application logger.</param>
    /// <param name="ownerUrl">One-click local owner admin URL.</param>
    /// <param name="guestUrl">Dedicated guest tunnel target URL.</param>
    [LoggerMessage(
        EventId = 1000,
        Level = LogLevel.Information,
        Message = "PullRequestReviewer listening on loopback only. Owner Studio & Admin: {OwnerUrl} | Guest Tunnel Target: {GuestUrl}")]
    internal static partial void LogLoopbackEndpoints(ILogger logger, string ownerUrl, string guestUrl);
}
