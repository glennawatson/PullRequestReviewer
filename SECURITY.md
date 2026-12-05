# Security Policy

## Supported versions

Security fixes ship in the latest release of PullRequestReviewer. Include the version or commit you tested.

## Reporting a vulnerability

Use GitHub's private vulnerability reporting form for PullRequestReviewer. Keep security reports, sample diffs and tunnel configurations in the private advisory thread.

**[Report a vulnerability](https://github.com/glennawatson/PullRequestReviewer/security/advisories/new)**

Describe the steps to reproduce the issue, the operating system and tunnel provider you tested, and the security impact. Remove tokens, session cookies and personal data before attaching logs or configuration files.

The maintainer will acknowledge the report and post updates in the thread. After a fix ships, the maintainer will coordinate disclosure and credit you in the advisory unless you prefer to stay anonymous.

Please do not open a public issue for a security problem.

## How PullRequestReviewer keeps you in control

- **You decide who can ask.** Collaborators need an invite link from you. You can revoke an invite at any time, and their pages sign out shortly after.
- **You decide what can be reviewed.** Only the organisations and repositories you list in Admin can be reviewed. Private repositories stay off for collaborators unless you turn them on.
- **You decide when sharing is on.** The tunnel only runs while you have it open, and Admin is never reachable through it.
- **Reviews are comments only.** The app posts the review itself. It never approves or merges, and the coding agent never gets your GitHub token.
- **Everything is logged.** Sign-ins, refused requests, reviews, invites, tunnel changes and settings changes are recorded. Admin shows the latest entries.

## Using it safely

1. **Close the tunnel when you are done.** Open it only while someone needs it.
2. **Keep invites short and personal.** Give each person their own invite, use the shortest lifetime that works, and revoke it when they no longer need access. Never post an invite link in a public place.
3. **Pick a tunnel that checks who is visiting.** The invite is always required, but a signed-in tunnel adds a second check:

   | Provider | Recommended setting |
   | --- | --- |
   | Microsoft Dev Tunnels | Leave anonymous access off, so only accounts you allow can connect. |
   | Cloudflare Quick Tunnel | Set allowed emails, so visitors must confirm a one-time PIN. |
   | Cloudflare named tunnel | Put a Cloudflare Access policy in front of the hostname. |
   | ngrok | Use a reserved domain with an OAuth or traffic policy. |
   | Tailscale | Prefer Serve (your tailnet only) over Funnel (the public internet). |

4. **Run reviews in a container.** Turn on **Admin > Review sandbox > Run each review in a fresh container**, and choose **Only allowed sites** so the agent can only reach the sites you allow. For a separate kernel per review, pick gVisor, libkrun or Kata Containers as the runtime. See the [setup guide](docs/setup.md).
5. **Keep the allow list small.** List only the organisations and repositories you are happy for others to request reviews on.
6. **Keep your tools up to date.** Update PullRequestReviewer, your coding agent CLI, `gh`, your tunnel CLI and your container images regularly.
7. **Keep the audit log.** The log is written through standard .NET logging under the `PullRequestReviewer.Audit` category. Send the console output to a file or log collector if you want a permanent record.
