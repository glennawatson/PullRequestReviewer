// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web;

var app = ReviewerWebAppBuilder.BuildApplication(args, configureOverrides: null);

var settings = app.Services.GetRequiredService<ReviewerSettingsStore>().CurrentOptions;

var inviteService = app.Services.GetRequiredService<InviteTokenService>();

var ownerLaunchUrl = string.Create(
    CultureInfo.InvariantCulture,
    $"http://127.0.0.1:{settings.OwnerPort}/#owner={inviteService.OwnerBootstrapToken}");

var guestTunnelTarget = string.Create(
    CultureInfo.InvariantCulture,
    $"http://127.0.0.1:{settings.GuestPort}");

_ = app.Lifetime.ApplicationStarted.UnsafeRegister(
    static state =>
    {
        var (logger, ownerUrl, guestUrl) = ((ILogger, string, string))state!;
        StartupLog.LogLoopbackEndpoints(logger, ownerUrl, guestUrl);
    },
    (app.Logger, ownerLaunchUrl, guestTunnelTarget));

await app.RunAsync().ConfigureAwait(false);
