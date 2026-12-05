// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Web.Security;

/// <summary>Static collaborator sign-in page. It has no inline script or style, so the Content Security Policy can forbid both.</summary>
public static class SignInPage
{
    /// <summary>Renders the page.</summary>
    /// <param name="showError">Whether to show the invalid-invite message.</param>
    /// <returns>HTML document.</returns>
    public static string Render(bool showError)
    {
        var errorBanner = showError
            ? """<div class="banner banner-error" role="alert">That invite is invalid, expired or has been revoked. Ask the host for a new link.</div>"""
            : string.Empty;

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <meta name="referrer" content="no-referrer" />
              <title>PullRequestReviewer · Collaborator sign-in</title>
              <link rel="icon" type="image/svg+xml" href="/favicon.svg" />
              <link rel="stylesheet" href="/app.css" />
              <script src="/invite.js" defer></script>
            </head>
            <body>
              <div class="signin-shell">
                <section class="card signin-card">
                  <div class="signin-brand">
                    <img src="/favicon.svg" alt="" width="40" height="40" />
                    <div>
                      <h1>PullRequestReviewer</h1>
                      <p class="muted">Quick AI code reviews, shared by a teammate.</p>
                    </div>
                  </div>
                  <p id="invite-status" class="muted" aria-live="polite">Open the invite link the host sent you, or paste the invite token here.</p>
                  {{errorBanner}}
                  <form id="invite-form" class="stack" method="post" action="/auth/redeem" autocomplete="off">
                    <div class="field">
                      <label for="token">Invite token</label>
                      <input id="token" name="token" type="password" placeholder="prr_..." maxlength="128" required />
                    </div>
                    <button type="submit" class="btn btn-primary btn-block">Sign in</button>
                  </form>
                  <p class="fine-print">Your session lasts up to seven days and ends when the host revokes the invite.</p>
                </section>
              </div>
            </body>
            </html>
            """;
    }
}
