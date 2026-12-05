// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Invite links carry the token after '#'. Browsers never send that part to a server, so the token stays out of
// tunnel logs, server logs and Referer headers. This script moves it into the sign-in form and posts it once.
document.addEventListener("DOMContentLoaded", function () {
  "use strict";

  var hash = window.location.hash;
  if (!hash || hash.length < 2) {
    return;
  }

  // Remove the token from the address bar and browser history before doing anything else.
  window.history.replaceState(null, "", window.location.pathname);

  var form = document.getElementById("invite-form");
  var input = document.getElementById("token");
  var status = document.getElementById("invite-status");
  if (!form || !input) {
    return;
  }

  input.value = decodeURIComponent(hash.substring(1));
  if (status) {
    status.textContent = "Signing you in...";
  }

  form.submit();
});
