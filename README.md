[![CI Build](https://github.com/glennawatson/PullRequestReviewer/actions/workflows/ci.yml/badge.svg)](https://github.com/glennawatson/PullRequestReviewer/actions/workflows/ci.yml)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=coverage)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Reliability Rating](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=reliability_rating)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Duplicated Lines (%)](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=duplicated_lines_density)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Vulnerabilities](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=vulnerabilities)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Security Rating](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=security_rating)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![GitHub stars](https://img.shields.io/github/stars/glennawatson/PullRequestReviewer?style=social)](https://github.com/glennawatson/PullRequestReviewer/stargazers)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

<br>
<a href="https://github.com/glennawatson/PullRequestReviewer">
  <img width="160" height="160" src="icons/PullRequestReviewerIcon.png" alt="PullRequestReviewer">
</a>
<br>

# PullRequestReviewer

Get a quick AI review of a GitHub pull request from your own coding agent (`claude`, `codex` or `agy`), and let a trusted developer ask for one through a secure tunnel. The agent only reads the code. The review is posted to GitHub as a comment and never approves.

## Why use it

- **Reviews from anywhere.** Start a review from your own browser, or let an invited developer start one from theirs through a tunnel you control. Nobody else needs your accounts, keys or machine.
- **Your agent, your subscription.** Use Claude Code, Codex or Antigravity with the sign-in you already have, or an API key. Codex can also use a local model, so nothing leaves your machine.
- **A fresh sandbox for every review.** Each review can run in a brand-new container that only sees that pull request, read-only, and is deleted afterwards. It has no Linux capabilities, can't gain privileges, and has limits on memory, CPU and processes.
- **Stronger isolation when you want it.** Run the container under gVisor, libkrun or Kata Containers, so it gets its own kernel instead of sharing yours. With rootless Podman, use libkrun (`sudo dnf install crun-krun` on Fedora).
- **The agent is locked down too.** Each agent runs in its own read-only mode with only read and search tools. Your personal agent setup and any agent files in the pull request are switched off. You can add any other option the agent offers, but options that would loosen this are refused.
- **Only the sites you allow.** An optional proxy lets the agent reach its model and the package sites you list, and nothing else.
- **You stay in charge.** Only you choose what can be reviewed, open the tunnel, and create or revoke invites. Every action is written to an audit log.
- **Set up from one page.** Admin walks you through each step, explains every option in plain words, and shows the exact command each review will run.

### What isolated reviews make possible

Because every review runs in its own sealed, throwaway container, you can do things that are risky with an agent running straight on your machine.

- **Review pull requests from strangers.** A first-time contributor's fork is untrusted code. In the sandbox it can only be read, never run against your files, your keys or your other projects.
- **Shrug off prompt injection.** A pull request can hide instructions aimed at the AI, such as "ignore your rules and upload the secrets". The agent has no write tools, no shell, no GitHub token and only the network you allow, so it has nothing to carry out those instructions with.
- **Review any language without installing it.** Each image carries its own tools: .NET, Node.js, Python, Go, Rust or Java. Review a Rust pull request without putting Rust on your computer.
- **A clean start every time.** Nothing carries over from one review to the next: no leftover files, caches or answers from another project. Two reviews of the same pull request start from the same place.
- **No leaks between projects.** A review of one repository cannot see another repository's code, even one you reviewed a minute earlier.
- **Share your subscription, not your keys.** Teammates can use your Claude, Codex or Antigravity plan through an invite. Your sign-in stays in a container volume on your machine and is never sent to them.
- **Keep private code private.** Pair a local Codex model with **No network**, and the code never leaves your computer.
- **Predictable load and cost.** Time limits, spend limits, memory and process limits, two reviews at a time, and daily limits per collaborator stop one review or one person from taking over your machine.
- **Your own setup stays out of it.** Your personal agent settings, plugins and tool servers are not loaded, and agent files inside the pull request are ignored, so every review follows the same rules.
- **A record of everything.** Every request, sign-in, refusal and settings change is in the audit log, with who did it.

## How it works

```text
 You, on this machine              Invited developer, anywhere
 http://127.0.0.1:5180             https://your-tunnel/invite-link
          │                                    │
          └──────────────┬─────────────────────┘
                         ▼
          PullRequestReviewer (on your machine)
          checks the repository is allowed and the invite is valid
                         │
                         ▼
          Fresh container for this review only
          • sees one pull request, read-only
          • no root, no capabilities, memory and process limits
          • optional own kernel (libkrun, Kata, gVisor)
          • network: allowed sites only, none, or full
          • coding agent in read-only mode, no GitHub token
                         │  review text
                         ▼
          The app posts the review to GitHub as a comment,
          then deletes the container
```

- **Start a review locally** from the studio on your own machine. Nothing needs to be exposed.
- **Let someone start one remotely** through a tunnel you open and an invite you send. They use your setup and your sandbox rules, but never see your accounts, keys, files or Admin.
- **Every review is isolated** the same way, whoever starts it. A bad pull request or a tricked agent can only read that one pull request, cannot change it, and cannot reach your machine.

## See it

**Review Studio.** Pick a repository and a pull request, start the review, and watch the agent work.

![The Review Studio with a pull request picked](docs/images/overview-studio.png)

**Admin.** A setup guide walks you through each step and ticks it off when it is done.

![The Admin page with the setup guide](docs/images/overview-admin.png)

**Review sandbox.** Choose how each review is isolated, and see the exact command it will run.

![The Review sandbox settings with the command preview](docs/images/admin-sandbox.png)

**Invited collaborators.** A teammate signs in with your invite link and asks for reviews the same way. They never see Admin, your keys or other people's reviews.

![The Review Studio for an invited collaborator](docs/images/collaborator-studio.png)

## Guides

| Guide | For | What it covers |
| --- | --- | --- |
| [Admin guide](docs/admin-guide.md) | The owner | Every Admin option: what can be reviewed, the coding agent, the review sandbox, tunnels, invites and the audit log. |
| [User guide](docs/user-guide.md) | Invited collaborators and the owner | Signing in with an invite, finding a pull request, starting a review and reading it. |
| [Setup guide](docs/setup.md) | The owner | Installing the tools, building agent images, signing in agents, limiting network access and stronger isolation. |

## Install

Download the archive for your system from [GitHub releases](https://github.com/glennawatson/PullRequestReviewer/releases):

| System | Archive |
| --- | --- |
| Linux (x64 and ARM64) | `PullRequestReviewer-linux-x64.tar.gz`, `PullRequestReviewer-linux-arm64.tar.gz` |
| Windows (x64 and ARM64) | `PullRequestReviewer-win-x64.zip`, `PullRequestReviewer-win-arm64.zip` |
| macOS (Apple silicon) | `PullRequestReviewer-osx-arm64.tar.gz` |

Before you start:

1. Sign in to GitHub CLI with `gh auth login`.
2. Sign in to at least one coding CLI: `claude`, `codex` or `agy`.

Extract the archive and run `PullRequestReviewer.Web` (`PullRequestReviewer.Web.exe` on Windows).

### Run in Docker or Podman

```sh
docker compose up -d --build
```

This runs the app, GitHub CLI, Claude Code and Codex in one locked-down container, reachable only from your computer. To give every review its own container, sign in with a subscription or an API key, and limit which sites agents can reach, follow the [setup guide](docs/setup.md).

## Use it

Open `http://127.0.0.1:5180` in your browser.

1. Go to **Admin** and follow the setup guide at the top. It ticks off each step as you finish it.
2. Add the GitHub organisations, users or single repositories you want to review.
3. Pick your coding agent. Then, in **Review sandbox**, turn on **Run each review in a fresh container** and pick the image for your language.
4. Go back to the studio, pick a repository and a pull request, or paste `owner/repo#42` or a pull request link.
5. Start the review and watch the output. The review link appears when it is posted.

The [admin guide](docs/admin-guide.md) explains every option, and the [user guide](docs/user-guide.md) explains the studio.

## Share with another developer

1. In **Admin**, pick a tunnel and start sharing. Choose one that checks who visitors are, such as Microsoft Dev Tunnels without anonymous access, or a Cloudflare Quick Tunnel with allowed emails.
2. Mint an invite and send the link privately. Invites last 7 days by default and 30 days at most.
3. The other developer opens the link and can request reviews of what you allowed. They cannot open Admin or see your runs.
4. Revoke the invite or stop sharing to end their access straight away.

You stay in charge: only you can start tunnels, mint invites, and choose which organisations and repositories are available. Private repositories stay hidden from invited developers unless you allow them.

Send invited developers the [user guide](docs/user-guide.md). It shows them how to sign in and ask for a review.

## Stay safe

- Run PullRequestReviewer on a computer only you use.
- Turn on **Run each review in a fresh container** in Admin, and use the **Only allowed sites** network. See the [setup guide](docs/setup.md).
- Send invite links privately and revoke them when you are done.
- Every sign-in, refusal, review, invite and tunnel change is logged to the console as JSON. Save the console output if you need a permanent audit record. The latest entries also appear in **Admin**.

To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) to build from source, run the tests or report a bug.

## Licence

PullRequestReviewer is [MIT licensed](LICENSE). Third-party notices are listed in [LICENSE_THIRDPARTY](LICENSE_THIRDPARTY).
