# Setting up PullRequestReviewer

This guide shows how to install PullRequestReviewer, sign in your coding agent, and keep each review isolated in its own container. It covers Docker, Podman and other common container tools, and every major language, including .NET.

For a tour of every Admin option, see the [admin guide](admin-guide.md). For how to use the Review Studio, see the [user guide](user-guide.md).

## Contents

1. [Choose a layout](#1-choose-a-layout)
2. [Before you start](#2-before-you-start)
3. [Build an agent image](#3-build-an-agent-image)
4. [Sign in your agent](#4-sign-in-your-agent)
5. [Limit what agents can reach](#5-limit-what-agents-can-reach)
6. [Turn on container reviews](#6-turn-on-container-reviews)
7. [Run the app in a container too](#7-run-the-app-in-a-container-too)
8. [How each container is locked down](#8-how-each-container-is-locked-down)
9. [Stronger isolation with a separate kernel](#9-stronger-isolation-with-a-separate-kernel)
10. [Troubleshooting](#10-troubleshooting)
11. [Sources](#11-sources)

## 1. Choose a layout

| Layout | Isolation | When to use it |
| --- | --- | --- |
| **A. App and agent on your machine** | Lowest. The agent runs in its own read-only mode, as your user. | Quick start, or when you only review your own code. |
| **B. App on your machine, each review in its own container** | **Recommended.** Each review gets a fresh, locked-down container that sees only the checkout, read-only. | Reviews for other people, or code you do not trust. |
| **C. App in a container, each review in a sibling container** | High, but the app container can start containers. | You want nothing installed on the host apart from a container engine. |
| **D. Everything in one container** (`compose.yaml`) | Medium. The agent shares the app's container. | Simple, self-contained setups. |

In every layout:

- the agent never gets your GitHub token;
- the app, not the agent, posts the review, and only as a comment;
- you stay in charge of tunnels, invites, and which organisations and repositories can be reviewed.

## 2. Before you start

You need:

1. **GitHub CLI**, signed in on the machine that runs the app: `gh auth login`. Or set `GH_TOKEN`.
2. **A coding agent account** for Claude Code, Codex or the Antigravity CLI (agy). A subscription or an API key both work; see [step 4](#4-sign-in-your-agent).
3. For layouts B, C and D, **a container engine**. Any tool with Docker-compatible `run` options works:

| Engine | Set "Container CLI" to | Notes |
| --- | --- | --- |
| Docker Engine or Docker Desktop | `docker` | Rootless mode is recommended on Linux. |
| Podman (rootless) | `podman` | Works out of the box on Fedora, RHEL and Ubuntu. |
| nerdctl (containerd, Rancher Desktop) | `nerdctl` | |
| Finch (macOS, Windows) | `finch` | |
| Colima or OrbStack (macOS) | `docker` | They provide the Docker CLI. |
| Any other | Full path to its CLI | Must accept `run --rm --read-only --cap-drop ...`. |

### Install the tools on your system

Pick your system. Each block installs GitHub CLI and Podman. Use Docker instead if you already have it. Then install the coding agents you want (below), and sign in to GitHub with `gh auth login`.

**Fedora, RHEL, CentOS Stream**

```sh
sudo dnf install gh podman
```

**Debian 12+ and Ubuntu 24.04+**

```sh
sudo apt update
sudo apt install gh podman
```

The `gh` package in Debian and Ubuntu can be a few versions behind. For the newest one, use [GitHub CLI's own apt repository](https://github.com/cli/cli/blob/trunk/docs/install_linux.md).

**Arch Linux and Manjaro**

```sh
sudo pacman -S github-cli podman
```

**openSUSE**

```sh
sudo zypper install gh podman
```

**macOS** (with [Homebrew](https://brew.sh))

```sh
brew install gh podman
podman machine init --now
```

On a Mac, containers run inside a small Linux virtual machine that `podman machine` creates. Docker Desktop, OrbStack and Colima work too; set **Container CLI** to `docker` for them.

**Windows** (PowerShell)

```powershell
winget install --id GitHub.cli
winget install --id RedHat.Podman
podman machine init --now
```

On Windows, containers run inside WSL 2. Docker Desktop (`winget install --id Docker.DockerDesktop`) works too; set **Container CLI** to `docker`.

#### Coding agents

Install one or more. Each installs to your user account, with no `sudo`.

| Agent | Linux and macOS | Windows (PowerShell) |
| --- | --- | --- |
| Claude Code | `curl -fsSL https://claude.ai/install.sh \| bash` | `irm https://claude.ai/install.ps1 \| iex` |
| Codex | `npm install -g @openai/codex`, or `brew install --cask codex` on macOS | `powershell -ExecutionPolicy ByPass -c "irm https://chatgpt.com/codex/install.ps1 \| iex"` |
| Antigravity CLI (agy) | `curl -fsSL https://antigravity.google/cli/install.sh \| bash` | `irm https://antigravity.google/cli/install.ps1 \| iex` |

You only need these on your machine for layout A. With the review sandbox on, the agent runs from the [agent image](#3-build-an-agent-image) instead, and you sign it in with a variable or a sign-in volume ([step 4](#4-sign-in-your-agent)).

## 3. Build an agent image

`docker/agent.Dockerfile` has one target per language. Each target starts from the official toolchain image and adds git, Node.js, Claude Code and Codex. It runs as a non-root user (`agent`, uid 10001). Build the one that matches the code you review:

| Language | Target | Base image |
| --- | --- | --- |
| C#, F#, .NET | `dotnet` | `mcr.microsoft.com/dotnet/sdk:11.0` |
| JavaScript, TypeScript | `node` | `node:24-bookworm` |
| Python | `python` | `python:3.14-slim` |
| Go | `go` | `golang:1` |
| Rust | `rust` | `rust:1` |
| Java, Kotlin | `java` | `eclipse-temurin:25-jdk` |

From the repository root:

```sh
# Docker
docker build -f docker/agent.Dockerfile --target dotnet -t pull-request-reviewer-agent:dotnet .

# Podman
podman build -f docker/agent.Dockerfile --target python -t pull-request-reviewer-agent:python .
```

Pin the agent versions with `--build-arg CLAUDE_CODE_VERSION=...` and `--build-arg CODEX_VERSION=...`. Change toolchain versions with `DOTNET_SDK_VERSION`, `NODE_VERSION`, `PYTHON_VERSION` or `JAVA_VERSION`.

Check the image:

```sh
docker run --rm pull-request-reviewer-agent:dotnet sh -c 'claude --version; codex --version; dotnet --version'
```

### Use your own image

You can use any image. It needs:

- the agent CLI (`claude`, `codex` or `agy`) on `PATH`;
- `git`;
- a non-root `USER` (recommended).

The simplest way is to build on one of the targets above:

```dockerfile
FROM pull-request-reviewer-agent:dotnet
USER root
RUN apt-get update && apt-get install --yes --no-install-recommends ripgrep && rm -rf /var/lib/apt/lists/*
USER 10001
```

### Add the Antigravity CLI (agy)

Google publishes agy through a native installer. Follow the [official install steps](https://antigravity.google/docs/install/) in a `RUN` step of your own image, built on one of the targets above, so `agy` ends up on `PATH`.

## 4. Sign in your agent

In container mode the app passes these variables into each agent container **by name only**, so their values never appear in a process list: `ANTHROPIC_*`, `CLAUDE_CODE_OAUTH_TOKEN`, `OPENAI_API_KEY`, `OPENAI_BASE_URL` and `GEMINI_API_KEY`. Set them in the environment of the app, not in the image. `GH_TOKEN` and `GITHUB_TOKEN` are never passed.

You have two ways to sign in:

- **A variable** (API key or long-lived token). Set it where the app runs. Nothing is stored in a volume.
- **A sign-in volume.** Sign in once inside a container, and the login is kept in a named volume. Set that volume as **Sign-in volume** in Admin. Use one volume per agent.

### Claude Code

| You have | Do this |
| --- | --- |
| A Claude subscription (Pro, Max, Team) | Run `claude setup-token` on any machine with a browser. Set the printed token as `CLAUDE_CODE_OAUTH_TOKEN` where the app runs. |
| An Anthropic API key | Set `ANTHROPIC_API_KEY` where the app runs. |
| You prefer a sign-in volume | `docker run -it --rm -v prr-claude-home:/agent-home -e HOME=/agent-home pull-request-reviewer-agent:dotnet claude`, then type `/login`. Set **Sign-in volume** to `prr-claude-home`. |

Claude Code's docs describe the token as "A long-lived OAuth token generated by `claude setup-token`. Use this for CI pipelines and scripts where browser login isn't available."

### Codex

| You have | Do this |
| --- | --- |
| A ChatGPT subscription | Sign in into a volume with device code: `docker run -it --rm -v prr-codex-home:/agent-home -e HOME=/agent-home pull-request-reviewer-agent:dotnet codex login --device-auth`. Set **Sign-in volume** to `prr-codex-home`. |
| An OpenAI API key | Set `OPENAI_API_KEY` where the app runs. |

OpenAI's docs recommend device code sign-in for machines without a browser: "run `codex login --device-auth` directly". Codex stores the login in `~/.codex/auth.json`, which is inside the volume.

### Antigravity CLI (agy)

| You have | Do this |
| --- | --- |
| A Gemini API key from Google AI Studio | Set `GEMINI_API_KEY` where the app runs, and set `"modelProvider": "gemini"` in `~/.gemini/antigravity-cli/settings.json` inside the sign-in volume. |
| A Google account | Sign in interactively into a volume: `docker run -it --rm -v prr-agy-home:/agent-home -e HOME=/agent-home your-agy-image agy`. Set **Sign-in volume** to `prr-agy-home`. |

Google's install page notes that the CLI "reads the credential only from `GEMINI_API_KEY` in the environment".

### Sign in with Podman or another engine

Replace `docker` with `podman`, `nerdctl` or `finch` in the commands above. With Podman on SELinux hosts, named volumes need no extra options.

## 5. Limit what agents can reach

By default an agent container can reach the internet. To allow only the hosts you choose, put agents on an **internal network** whose only way out is an **allow-list proxy**:

```text
agent container --(prr-agents, internal)--> prr-egress (Squid) --> allowed hosts only
```

1. Start the proxy and create the network:

   ```sh
   docker compose -f docker/egress/compose.yaml up -d
   # or
   podman compose -f docker/egress/compose.yaml up -d
   ```

2. In **Admin > Review sandbox > 3. Network**, choose **Only allowed sites**. This sets the network to `prr-agents` and the proxy to `http://prr-egress:3128`. If you changed those names, choose **My own network and proxy** and type them in.

3. Edit `docker/egress/allowed-domains.txt` to open only what your reviews need, then restart the proxy (`docker restart prr-egress`).

| Block in the file | Opens | Needed for |
| --- | --- | --- |
| Claude Code | `.anthropic.com`, `.claude.ai`, `.claude.com` | Claude Code |
| Codex | `.openai.com`, `.chatgpt.com` | Codex |
| Antigravity | `generativelanguage.googleapis.com` | agy with a Gemini key |
| GitHub | `github.com`, `api.github.com`, `.githubusercontent.com` | Reading public code and docs |
| .NET | `.nuget.org` | NuGet package lookups |
| JavaScript | `registry.npmjs.org` | npm package lookups |
| Python | `pypi.org`, `files.pythonhosted.org` | PyPI package lookups |
| Go | `proxy.golang.org`, `sum.golang.org` | Go module lookups |
| Rust | `index.crates.io`, `static.crates.io` | Crate lookups |
| Java | `repo.maven.apache.org`, `repo1.maven.org` | Maven lookups |

A leading dot also allows every subdomain. Squid refuses a host that a leading-dot entry already covers, so list each domain once. Only HTTPS on port 443 is allowed. Every request, allowed or refused, is logged to the proxy's output: `docker logs prr-egress`.

Check it works:

```sh
NET="--network prr-agents -e HTTPS_PROXY=http://prr-egress:3128 -e https_proxy=http://prr-egress:3128"

# Allowed: prints a commit
docker run --rm $NET pull-request-reviewer-agent:dotnet git ls-remote https://github.com/glennawatson/PullRequestReviewer HEAD

# Not on the list: "CONNECT tunnel failed, response 403"
docker run --rm $NET pull-request-reviewer-agent:dotnet git ls-remote https://gitlab.com/gitlab-org/gitlab HEAD

# Without the proxy there is no way out: "Could not resolve host"
docker run --rm --network prr-agents pull-request-reviewer-agent:dotnet git ls-remote https://github.com/glennawatson/PullRequestReviewer HEAD
```

The app sets `HTTPS_PROXY`, `HTTP_PROXY`, their lower-case forms and `NODE_USE_ENV_PROXY=1` inside each agent container, so Node.js, Rust and Go tools all use the proxy.

## 6. Turn on container reviews

Open **Admin** on the owner page (`http://127.0.0.1:5180/admin`). The setup guide at the top shows what is left to do. Each step links to its section.

**2. Coding agent** sets up the AI:

| Field | Meaning |
| --- | --- |
| Agent | Claude Code, Codex or Antigravity. |
| Model, Effort | Leave on the defaults unless you need more. Higher effort is slower and costs more. |
| Time limit | Minutes before a review is stopped. |
| Review guidance | Your own instructions, added to every prompt. Collaborators cannot see or change it. |
| Fallback models, Spend limit | Claude Code only. Models to try when the main one is busy, and the most one review may spend. |
| Local model | Codex only. Use `ollama` or `lmstudio` on your own machine instead of OpenAI. |

**3. Review sandbox** sets up the container. Switch on **Run each review in a fresh container**, then work through the five groups:

| Group | Field | Example | Meaning |
| --- | --- | --- | --- |
| 1. Container | Container CLI | `podman` | Any CLI from [step 2](#2-before-you-start). |
| | Agent image | `pull-request-reviewer-agent:dotnet` | The image from [step 3](#3-build-an-agent-image). Pick the one for your language. |
| | Download the image | Only when missing | When the engine pulls the image. |
| 2. Isolation | Runtime | Standard container | Choose gVisor, libkrun or Kata for a separate kernel. See [step 9](#9-stronger-isolation-with-a-separate-kernel). |
| 3. Network | What the agent can reach | Only allowed sites | Uses the proxy from [step 5](#5-limit-what-agents-can-reach). **No network** suits local models. |
| 4. Sign-in | Sign-in volume | `prr-claude-home` | Optional. The volume from [step 4](#4-sign-in-your-agent). Leave blank to use API keys. |
| 5. Limits | Memory, CPUs, Processes, Scratch space | 4096, 2, 512, 1024 | Limits per review. |

**What each review runs** shows the exact command for your settings. Only options you change are added. If a value is not safe, for example an image name starting with `-`, the box shows the problem instead and the settings are not saved. Every save is written to the audit log.

## 7. Run the app in a container too

### Layout D: everything in one container

`compose.yaml` builds an image with the app, git, GitHub CLI, Claude Code and Codex, and publishes both ports on `127.0.0.1` only:

```sh
GH_TOKEN=... ANTHROPIC_API_KEY=... docker compose up -d --build
```

Keep the same port numbers inside and outside the container. The owner page checks them.

### Layout C: app in a container, each review in a sibling container

The app container needs a container CLI and the engine's socket. **Anyone who can use that socket can start containers.** With rootful Docker that means root on the host, as Docker's docs explain: "only trusted users should be allowed to control your Docker daemon". Prefer rootless Podman or rootless Docker for this layout, or use layout B.

The app image includes `podman-remote` by default. For Docker, build it with `--build-arg CONTAINER_CLI=docker.io`.

The checkout path the app passes to the engine must exist on the host. Mount a work folder at **the same path** inside and outside, and point `TMPDIR` at it.

**Podman (rootless):**

```sh
systemctl --user enable --now podman.socket
mkdir -p "$HOME/.local/share/prr-work"

podman build -t pull-request-reviewer:local .
podman run -d --name prr \
  --userns=keep-id:uid=1654,gid=1654 --security-opt label=disable \
  --read-only --cap-drop ALL --security-opt no-new-privileges \
  --tmpfs /tmp:rw,size=1g \
  -p 127.0.0.1:5180:5180 -p 127.0.0.1:5181:5181 \
  -v prr-config:/home/app/.config/pull-request-reviewer \
  -v "$XDG_RUNTIME_DIR/podman/podman.sock:/run/podman/podman.sock" \
  -e CONTAINER_HOST=unix:///run/podman/podman.sock \
  -v "$HOME/.local/share/prr-work:$HOME/.local/share/prr-work" \
  -e TMPDIR="$HOME/.local/share/prr-work" \
  -e GH_TOKEN -e CLAUDE_CODE_OAUTH_TOKEN \
  pull-request-reviewer:local
```

Then set **Container CLI** to `podman-remote` in Admin. `keep-id` maps your user to the app user, so it can use your socket and work folder. `label=disable` lets it reach the socket on SELinux hosts.

**Docker:**

```sh
docker build --build-arg CONTAINER_CLI=docker.io -t pull-request-reviewer:local .
docker run -d --name prr \
  --read-only --cap-drop ALL --security-opt no-new-privileges \
  --tmpfs /tmp:rw,size=1g \
  -p 127.0.0.1:5180:5180 -p 127.0.0.1:5181:5181 \
  -v prr-config:/home/app/.config/pull-request-reviewer \
  -v /var/run/docker.sock:/var/run/docker.sock \
  --group-add "$(stat -c %g /var/run/docker.sock)" \
  -v /var/tmp/prr-work:/var/tmp/prr-work -e TMPDIR=/var/tmp/prr-work \
  -e GH_TOKEN -e ANTHROPIC_API_KEY \
  pull-request-reviewer:local
```

Then set **Container CLI** to `docker`. Create `/var/tmp/prr-work` first and make it writable by uid 1654.

## 8. How each container is locked down

Every review container is started with these options. You do not need to set them.

| Option | Effect |
| --- | --- |
| `--rm` and a unique `--name` | Removed when the review ends. The app also force-removes it by name after a cancel or time-out. |
| `--read-only` | Nothing in the image can be changed. |
| `--cap-drop ALL` | No Linux capabilities, even for root. |
| `--security-opt no-new-privileges` | `sudo`, `su` and setuid programs cannot raise privileges. |
| `--pids-limit`, `--memory` | One review cannot exhaust the host. |
| `--tmpfs /tmp` and an in-memory home | The only writable places, unless you set a sign-in volume. Both disappear afterwards. |
| `--volume <checkout>:/workspace:ro,z` | The only host folder the container sees, and it is read-only. `z` relabels it for SELinux. |
| `--env NAME` | Credentials are passed by name, never as values on the command line. |
| No GitHub token | The agent cannot push, approve or comment. The app posts the review after checking it for secrets. |

The agent CLI also runs in its own read-only mode inside the container, with your own customisations and any agent files in the pull request switched off:

| Agent | Locked options |
| --- | --- |
| Claude Code | `--restricted` with only the Read, Grep and Glob tools, `--safe-mode` (no CLAUDE.md, skills, plugins, hooks or MCP servers), no permission prompts, nothing saved. |
| Codex | `--sandbox read-only`, `--ignore-user-config`, `--ignore-rules` (no `.rules` files), `--ephemeral`. |
| agy | `--mode plan`, `--sandbox`, `--disable-slash-commands`. |

Admin only adds the options you fill in: model, fallback model, effort, budget, local model and extra arguments.

Under **Advanced**, **More options** lists the agent options that help in the review sandbox, as switches with a short explanation:

| Agent | Option | Why |
| --- | --- | --- |
| Claude Code | `--verbose` | Shows each step the agent takes in the live log. |
| Claude Code | `--exclude-dynamic-system-prompt-sections` | Keeps the machine's folders and git status out of the prompt. |
| Codex | `--skip-git-repo-check` | Lets Codex run when git does not trust the checkout, which can happen in a container where the files belong to another user. |
| Codex | `--color=never` | Keeps colour codes out of the live log. |

agy has none: its useful settings (model and effort) are fields of their own. Ticking a switch adds the option to **Extra options**.

**Extra options** takes any other option from the agent's own `--help`, separated by spaces, so a value cannot contain spaces. Use **Review guidance** for extra instructions to the agent. Options that would undo the lockdown are refused when you save, in both `--option` and `--option=value` form. That covers:

- anything that skips permissions or adds tools, agents, plugins, MCP servers, folders or settings;
- anything that loads another conversation, such as `--continue`, `--resume` or `--conversation`, because its contents could end up in a public review;
- anything that moves the session somewhere else: a worktree, the cloud, a remote server, the desktop app or remote control.

For more isolation:

- use a rootless engine (rootless Podman or rootless Docker);
- use the egress proxy from [step 5](#5-limit-what-agents-can-reach);
- use a separate sign-in volume per agent, or a token variable and no volume at all;
- keep the default seccomp and AppArmor or SELinux profiles. Never add `--privileged`;
- run each review on its own kernel, as described in the next section.

## 9. Stronger isolation with a separate kernel

A normal container shares your machine's kernel. These runtimes give each review its own kernel, so a kernel bug inside the container cannot reach your machine. Choose one under **Review sandbox > 2. Isolation > Runtime**.

| Runtime | How it isolates | Needs |
| --- | --- | --- |
| **libkrun** (`krun`) | A tiny virtual machine per container. | KVM, Podman, and the `crun-krun` package. |
| **Kata Containers** (`kata`) | A lightweight virtual machine per container. | KVM and the `kata-containers` package. |
| **gVisor** (`runsc`) | A kernel written in Go that runs in user space. | The `runsc` binary. No KVM needed. Docker or rootful Podman; see the note below for rootless Podman. |

Check that your machine has KVM:

```sh
ls -l /dev/kvm
```

### Fedora, RHEL and CentOS Stream

```sh
# libkrun microVMs for Podman (recommended on Fedora)
sudo dnf install crun-krun

# Kata Containers
sudo dnf install kata-containers
```

Podman already knows both runtimes by name. Try one:

```sh
podman run --rm --runtime krun pull-request-reviewer-agent:dotnet uname -r
podman run --rm --runtime kata pull-request-reviewer-agent:dotnet uname -r
```

Each prints a kernel version that differs from `uname -r` on your machine, because the container runs on its own kernel.

gVisor has no Fedora package (`gvisor-tap-vsock` in the Fedora repositories is Podman's network helper, not gVisor). Install the release tarball from [gVisor's install page](https://gvisor.dev/docs/user_guide/install/). It holds `runsc`, the containerd shim and a `gvisor-bin/` folder that `runsc` needs next to it:

```sh
ARCH=$(uname -m)
URL=https://storage.googleapis.com/gvisor/releases/release/latest/${ARCH}
curl -fL -O ${URL}/gvisor.tar.zstd -O ${URL}/gvisor.tar.zstd.sha512
sha512sum -c gvisor.tar.zstd.sha512
sudo tar --zstd -xf gvisor.tar.zstd -C /usr/local/bin
rm -f gvisor.tar.zstd gvisor.tar.zstd.sha512
```

Older guides download `runsc` on its own; gVisor no longer publishes it that way.

Then tell your container engine about it.

Docker:

```sh
sudo runsc install
sudo systemctl restart docker
docker run --rm --runtime runsc pull-request-reviewer-agent:dotnet uname -r
```

Podman: add it to `~/.config/containers/containers.conf` (or `/etc/containers/containers.conf` for every user):

```toml
[engine.runtimes]
runsc = ["/usr/local/bin/runsc"]
```

```sh
sudo podman run --rm --runtime runsc --security-opt label=disable pull-request-reviewer-agent:dotnet uname -r
```

Then pick **gVisor (runsc)** as the runtime in **Review sandbox**.

**gVisor and rootless Podman on Fedora:** tested with Podman 6.2.1 and gVisor release-20261130.0, gVisor does not start under rootless Podman with the default settings. `runsc` refuses SELinux labels ("SELinux is not supported"), and it cannot create the cgroups that enforce the memory and process limits ("requires interactive authentication" or "cgroup.subtree_control: permission denied"). It does start with `--security-opt label=disable --runtime-flag ignore-cgroups`, but then the memory and process limits are not enforced. On rootless Podman, use **libkrun** instead: it keeps every lockdown option, including the limits, and runs each review on its own kernel. Use gVisor with Docker or rootful Podman.

### Debian and Ubuntu

gVisor has its own apt repository:

```sh
curl -fsSL https://gvisor.dev/archive.key | sudo gpg --dearmor -o /usr/share/keyrings/gvisor-archive-keyring.gpg
echo "deb [arch=$(dpkg --print-architecture) signed-by=/usr/share/keyrings/gvisor-archive-keyring.gpg] https://storage.googleapis.com/gvisor/releases release main" | sudo tee /etc/apt/sources.list.d/gvisor.list
sudo apt update
sudo apt install runsc
```

With Docker installed, the package registers `runsc` with Docker for you. For Kata Containers, use [its releases](https://github.com/kata-containers/kata-containers/releases).

### Arch Linux

gVisor is in the AUR as `gvisor-bin`, for example with `yay -S gvisor-bin`. Kata Containers and libkrun are also in the AUR.

### Other Linux systems

Use gVisor's release tarball, as shown for Fedora above. It works on any x86_64 or ARM64 Linux.

### macOS

Docker and Podman already run containers inside a Linux virtual machine on a Mac, so your Mac's own system is never shared with a review. With Podman 6, that machine uses libkrun by default. The runtimes above run inside that machine, not on macOS itself, so you rarely need them.

### Windows

Docker Desktop and Podman run containers inside WSL 2, a Linux virtual machine, so Windows itself is never shared with a review. To also give each review its own kernel, install gVisor inside your WSL 2 distribution with the Debian and Ubuntu steps above, and use Docker there.

Claude Code on the web runs each session in an isolated, Anthropic-managed virtual machine. These runtimes give your local reviews the same kind of boundary.

## 10. Troubleshooting

These steps were tested with rootless Podman 6.2 on Fedora with SELinux enforcing: every agent image, the hardened run options, the read-only checkout, the egress proxy (allowed host, refused host, no route without the proxy) and layout C through the Podman socket. The same steps were also run under rootless Docker Engine 29.10.1: the hardened run options with the .NET agent image (non-root user, read-only checkout and root file system, no capabilities, `no-new-privileges`, no container left behind) and the egress proxy on an internal network (allowed hosts reached, other hosts and plain HTTP refused, no route without the proxy, every request in `docker logs prr-egress`). nerdctl and Finch accept the same options but were not run.

| Problem | Fix |
| --- | --- |
| `Permission denied` reading `/workspace` on Fedora or RHEL | The app already adds `z`. If you mount extra folders yourself, add `:z` to them as well. |
| `--memory` or `--pids-limit` rejected with rootless Podman | Your system does not delegate those cgroup controllers to users. See Podman's rootless tutorial, or use a rootful engine. |
| `Could not resolve proxy: prr-egress` | The proxy is not running, or the agent is not on `prr-agents`. Run `docker ps` and `docker logs prr-egress`. |
| Squid exits with "is a subdomain of" | Remove the host that a leading-dot entry already covers. |
| Docker Desktop on Windows cannot mount the checkout | Make sure the drive is shared with Docker Desktop. |

## 11. Sources

Quotes in this guide come from:

- Docker, [`docker network create`](https://docs.docker.com/reference/cli/docker/network/create/): "Containers on an internal network may communicate between each other, but not with any other network, as no default route is configured and firewall rules are set up to drop all traffic to or from other networks."
- Docker, [`docker container run`](https://docs.docker.com/reference/cli/docker/container/run/): "The `--read-only` flag mounts the container's root filesystem as read only prohibiting writes to locations other than the specified volumes for the container." On `no-new-privileges`: "commands that raise privileges such as `su` or `sudo` no longer work."
- Docker, [Docker Engine security](https://docs.docker.com/engine/security/): "only trusted users should be allowed to control your Docker daemon."
- Docker, [Rootless mode](https://docs.docker.com/engine/security/rootless/): "Rootless mode lets you run the Docker daemon and containers as a non-root user to mitigate potential vulnerabilities in the daemon and the container runtime."
- Anthropic, [Claude Code authentication](https://code.claude.com/docs/en/authentication): `CLAUDE_CODE_OAUTH_TOKEN` and `claude setup-token`.
- OpenAI, [Codex authentication](https://developers.openai.com/codex/auth): `codex login --device-auth` and `~/.codex/auth.json`.
- Anthropic, [Claude Code sandbox environments](https://code.claude.com/docs/en/sandbox-environments): Claude Code on the web runs each session in an isolated, Anthropic-managed virtual machine.
- gVisor, [Installation](https://gvisor.dev/docs/user_guide/install/): installing `runsc` and registering it with Docker.
- Google, [Antigravity CLI install and authentication](https://antigravity.google/docs/install/): `GEMINI_API_KEY` and `modelProvider`.
