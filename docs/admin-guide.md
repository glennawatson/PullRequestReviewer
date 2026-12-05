# Admin guide

This guide is for the owner.
The owner is the person who runs PullRequestReviewer on their own computer.
It explains every part of the **Admin** page, every setting, and what happens when you change it.

If you were sent an invite link, read the [user guide](user-guide.md) instead.
To install the app, build agent images or set up containers, read the [setup guide](setup.md).

## How to read the screenshots

Each screenshot has numbered markers.
A blue ring shows the part of the page, and the number beside it matches the row with that number in the table below the picture.
Pictures marked **Close-up** are zoomed in on one small part of the page, so the detail is easy to read.

## Contents

1. [Key terms](#key-terms)
2. [Open Admin](#open-admin)
3. [The page header](#the-page-header)
4. [Follow the setup guide](#follow-the-setup-guide)
5. [Choose what can be reviewed](#choose-what-can-be-reviewed)
6. [Pick a coding agent](#pick-a-coding-agent)
7. [Isolate each review in a sandbox](#isolate-each-review-in-a-sandbox)
8. [Share with collaborators through a tunnel](#share-with-collaborators-through-a-tunnel)
9. [Invite a collaborator](#invite-a-collaborator)
10. [Read the security audit log](#read-the-security-audit-log)
11. [Start your own reviews](#start-your-own-reviews)
12. [Limits that protect your computer](#limits-that-protect-your-computer)

## Key terms

These words have a fixed meaning in this guide.

- A **coding agent** is the AI program that reads the pull request and writes the review. PullRequestReviewer works with Claude Code (`claude`), OpenAI Codex (`codex`) and Google Antigravity (`agy`).
- A **container** is a sealed box that runs a program apart from the rest of your computer.
- An **image** is the template a container starts from. It holds the coding agent and the tools for one programming language.
- The **review sandbox** is the container each review runs in. It holds one pull request and is deleted when the review ends.
- A **runtime** is the part of the container program that starts the container.
- A **tunnel** is a secure link from the internet to one port on your computer. It lets someone outside your network reach the app.
- A **collaborator** is a person you invite to ask for reviews through the tunnel.
- An **invite** is a private link that signs one collaborator in.
- The **audit log** is the app's record of security events, such as sign-ins and settings changes.

## Open Admin

Start the app and open `http://127.0.0.1:5180/admin` in your browser.
Admin only answers on your own computer.
No tunnel can reach it, so only you can change these settings.

![The Admin page with the setup guide at the top](images/overview-admin.png)

The page starts with a short summary and the setup guide.
The six numbered sections follow it, in the order you should fill them in.

Every change you save shows a green message at the top of the page.
A red message means the value was refused, and it says why.
Nothing is saved until the whole section is valid.
Every saved change is also written to the [audit log](#read-the-security-audit-log).

## The page header

The header is the same on every owner page.

![Close-up of the owner page header](images/zoom-header-owner.png)

| # | Part | What it shows |
| --- | --- | --- |
| 1 | Sharing status | **Not shared** means no tunnel is open. **Sharing** shows the public address collaborators use. |
| 2 | **Review** | Opens the Review Studio, where you start reviews. |
| 3 | **Admin** | Opens this page. |
| 4 | **Owner** | Shows you are signed in as the owner. You never need a password on your own computer. |

## Follow the setup guide

The setup guide sits at the top of Admin.
It has five steps, in the order you should do them.
Each step gets a green tick when it is done.
Press a step to jump to its section.

![The setup guide with every step ticked](images/admin-setup-guide.png)

| # | Step | Done when |
| --- | --- | --- |
| 1 | Choose what can be reviewed | You have listed at least one organisation, user or repository. |
| 2 | Pick a coding agent | The agent you chose is installed, or the container program is installed and the image will provide the agent. |
| 3 | Isolate each review | **Run each review in a fresh container** is on. |
| 4 | Share with collaborators | A tunnel is open. This step is optional. |
| 5 | Invite someone | At least one invite is active. This step is optional. |

You only need the first three steps to review pull requests yourself.
The last two are for letting other people ask for reviews.

## Choose what can be reviewed

Section 1, **What can be reviewed**, sets which repositories anyone can review.
This includes you.
A repository that is not on the list cannot be reviewed, even if someone pastes its link.

![The What can be reviewed section with four repositories listed](images/admin-scope.png)

| # | Setting | What it does | Example |
| --- | --- | --- | --- |
| 1 | **Whole organisations or users** | Type a GitHub organisation or user name and press **Add**. Every repository they own can be reviewed, including new ones created later. | `reactiveui` |
| 2 | **Single repositories** | Type `owner/repo` and press **Add**. Only that repository can be reviewed. Use this for a short, exact list. | `reactiveui/refit` |
| 3 | The list | Each name you added. Press the cross on a name to remove it. | |
| 4 | **Let collaborators review private repositories** | Off by default. When it is off, collaborators only see and review public repositories. When it is on, they can also review private repositories on your list. The review is posted to the pull request, where only people with access can read it. | |
| 5 | **Local checkout to clone from (faster)** | Enter an owner or `owner/repo`, then the folder that holds your copy, and press **Map**. Reviews of that repository copy from your folder instead of downloading it again. Your folder is only read, never changed. | `reactiveui/ReactiveUI` and `/home/you/source/ReactiveUI` |
| 6 | **GitHub token override** | Leave blank to use the account you signed in to with `gh auth login`. Enter a token only to use a different GitHub account. The token is stored in your settings file, which only your user account can read. | |
| 7 | **Save** | Saves the whole section. | |

Settings 5 and 6 are inside **Local clones and GitHub token**.
Press that heading to open it.

Names must be valid GitHub names.
The app refuses anything else, so a typing mistake cannot widen what is allowed.
You can list up to 500 owners and 500 repositories.

## Pick a coding agent

Section 2, **Coding agent**, chooses the AI that writes the review.
The agent only gets read and search tools.
It never sees your GitHub token, because the app posts the review itself.

![The Coding agent section with guidance and one extra option ticked](images/admin-agent.png)

| # | Setting | What it does | Default |
| --- | --- | --- | --- |
| 1 | Status badge | **Installed** means the agent was found on this computer. **Container CLI found** means the container program was found, and the agent comes from the image. **Not found** means you still need to install one of them. | |
| 2 | **Agent** | Pick Claude Code, OpenAI Codex or Google Antigravity. The hint below says how to sign in to it. | Claude Code |
| 3 | **Model** | Leave blank to use the agent's own default. Enter a model name to choose one, such as `opus` or `gpt-5`. | Agent default |
| 4 | **Effort** | How hard the agent thinks. Choose from **Agent default**, **Low**, **Medium**, **High**, **Extra high** or **Max**. Higher effort finds more but is slower and costs more. | Agent default |
| 5 | **Time limit (min)** | The longest a review may run, from 1 to 1,440 minutes. The review stops when time runs out, and nothing is posted. | 20 |
| 6 | **Review guidance** | Extra instructions added to the end of every review prompt, up to 4,000 characters. Only you can change this, and collaborators never see it. | Blank |
| 7 | **Fallback models** | Claude Code only. Models to try, in order, when the main model is busy. | Blank |
| 8 | **Spend limit (USD)** | Claude Code only. The most one review may spend, from 0.01 to 10,000 US dollars. It only works with an API key, not a subscription. | None |
| 9 | **Executable path** | Leave blank to find the agent on your `PATH`. This only applies when reviews run on this computer. In the sandbox, the image's own agent runs. | Found on `PATH` |
| 10 | **More options** | Switches for extra agent options that are safe to use. See the close-up below. | All off |
| 11 | **Extra options** | Any other option the agent accepts, typed as you would on the command line, up to 32 options. | Blank |

Codex has one more setting, **Local model**.
It runs the review on a model on your own computer, so the code never leaves it.
**Off: use OpenAI** sends the code to OpenAI as usual.

Settings 9 to 11 are inside **Advanced**.
Press **Save agent** when you are done.

### Good review guidance

Review guidance works best when it is short and specific.
These are good examples:

- "Focus on thread safety and changes to the public API."
- "Point out missing tests for new behaviour."
- "Our style guide is in docs/STYLE.md. Check the pull request against it."

Guidance cannot give the agent more power.
It cannot turn on write tools, a shell or the network.

### More options

![Close-up of the More options switches](images/zoom-more-options.png)

Each switch adds one option to **Extra options**.
Turning a switch off removes it again.

| Agent | Option | What it does |
| --- | --- | --- |
| Claude Code | `--verbose` | Shows each step the agent takes in the live output. Useful when a review does something you did not expect. |
| Claude Code | `--exclude-dynamic-system-prompt-sections` | Leaves this computer's details, such as folders and git status, out of the prompt. The review only sees the pull request. |
| Codex | `--skip-git-repo-check` | Lets Codex run in a folder it does not see as a git repository. |
| Codex | `--color=never` | Removes colour codes, so the live output is plain text. |

Antigravity has no extra switches.

### Options that are always on, and options that are refused

The app always adds the options that keep the agent read-only.
For example, Claude Code always runs with `--restricted`, `--safe-mode` and only the `Read`, `Grep` and `Glob` tools.

Some options are refused in **Extra options**, and the page says why.
They are options that would:

- give the agent write, shell or network tools;
- let it read other folders;
- load another conversation, plugin or agent;
- or skip its permission checks.

The full lists are in the [setup guide](setup.md#8-how-each-container-is-locked-down).

## Isolate each review in a sandbox

Section 3, **Review sandbox**, sets where each review runs.
Turn on **Run each review in a fresh container**.
Each review then gets a new container that only sees that one pull request.
The pull request is read-only, and the container is deleted when the review ends.

You need Docker, Podman, nerdctl or Finch, and an agent image.
The [setup guide](setup.md#3-build-an-agent-image) shows how to build one.

![The Review sandbox section set to Podman, libkrun and allowed sites only](images/admin-sandbox.png)

| # | Part | What it controls |
| --- | --- | --- |
| 1 | **Run each review in a fresh container** | Turns the sandbox on or off. When it is off, the agent runs on this computer in its own read-only mode. |
| 2 | **1. Container** | Which container program and image to use, and when to download the image. |
| 3 | **2. Isolation** | Whether the container shares your computer's kernel or gets its own. |
| 4 | **3. Network** | What the agent can reach on the network. |
| 5 | **4. Sign-in** | How the agent signs in to its AI service from inside the container. |
| 6 | **5. Limits** | How much memory, processor time, processes and temporary space a review may use. |
| 7 | **What each review runs** | The exact command the next review will run. It changes as you change the settings. |

Press **Save sandbox** when you are done.
The close-ups below explain each group.

### 1. Container

![Close-up of the Container settings](images/zoom-container.png)

| # | Setting | What it does | Default |
| --- | --- | --- | --- |
| 1 | **Container CLI** | The program that runs containers: `docker`, `podman`, `nerdctl` or `finch`. Pick from the list, or type the full path to the program. | `docker` |
| 2 | **Agent image** | The image that holds the agent and the tools for your language. The list offers `pull-request-reviewer-agent:` with `dotnet`, `node`, `python`, `go`, `rust` and `java`. You can type your own image name instead. | `dotnet` image |
| 3 | **Download the image** | When to download the image. **Engine default** lets the container program decide. **Only when missing** downloads it once. **Check for updates every review** always checks. **Never (use the local image)** only uses an image already on this computer. | Engine default |

Pick the image that matches the code you review.
The agent can then read the project the way a developer would, with the right language tools at hand.

### 2. Isolation

![Close-up of the Isolation settings with Other runtime open](images/zoom-runtime.png)

Some runtimes give the container its own kernel.
The kernel is the core of the operating system.
With its own kernel, a fault inside the container cannot reach your computer's kernel.

| Runtime | What it does | Needs |
| --- | --- | --- |
| **Standard container (engine default)** | Shares your computer's kernel, like most containers. Good for most people. | Nothing extra |
| **gVisor (runsc): user-space kernel** | Runs the agent on gVisor's own kernel. | Docker or rootful Podman |
| **libkrun (krun): microVM, Podman** | Runs the container in a tiny virtual machine with its own kernel. The best choice for rootless Podman. | KVM and the `crun-krun` package |
| **Kata Containers: lightweight VM** | Runs the container in a light virtual machine with its own kernel. | KVM and Kata Containers |

Marker 1 is the list of runtimes.
Marker 2 is **Runtime name**, inside **Other runtime**.
Type the name of any other runtime you have set up there.
The [setup guide](setup.md#9-stronger-isolation-with-a-separate-kernel) shows how to install each one.

### 3. Network

![Close-up of the Network setting](images/zoom-network.png)

Marker 1 is **What the agent can reach**.
Marker 2 is the hint, which changes to explain the choice you made.

| Choice | What it does | When to use it |
| --- | --- | --- |
| **Only allowed sites (recommended)** | The agent can only reach the sites in `allowed-domains.txt`, such as its AI service and your package sites. It uses the `prr-agents` network and the `prr-egress` proxy. | Almost always. The [setup guide](setup.md#5-limit-what-agents-can-reach) shows how to start them. |
| **Full internet** | The agent can reach any site. | Only for quick tests. A tricked agent could send data anywhere. |
| **No network (local models only)** | No network at all. | With a local model. Hosted AI services will not work. |
| **My own network and proxy** | Shows **Network** and **Egress proxy**, for a network and proxy you set up yourself. | When you already run your own proxy. |

### 4. Sign-in

**Sign-in volume** is the name of a container volume that holds your agent's sign-in.
Use it to review with a subscription instead of an API key.
Sign the agent in to the volume once, as the [setup guide](setup.md#4-sign-in-your-agent) shows, then type its name here.
Leave it blank if you use an API key.

The volume is the only place the container can write that lasts after the review.
It holds the sign-in and nothing from the pull request.

### 5. Limits

![Close-up of the Limits settings](images/zoom-limits.png)

| # | Setting | What it does | Default |
| --- | --- | --- | --- |
| 1 | **Memory (MB)** | The most memory the container may use. The review stops if it uses more. | 4096 |
| 2 | **CPUs** | How many processor cores it may use. Blank means no limit. | No limit |
| 3 | **Processes** | The most programs it may run at once. This stops a runaway process from filling your computer. | 512 |
| 4 | **Scratch space (MB)** | Space for temporary files. It is kept in memory and deleted with the container. | 1024 |
| 5 | Always on | Protections you cannot turn off. | |

The always-on protections are:

- the container's files are read-only;
- it has no special Linux powers, called capabilities;
- it cannot gain more powers while it runs;
- and the pull request is mounted read-only.

### What each review runs

![Close-up of the command preview](images/zoom-command-preview.png)

This box shows the exact command for the next review.
It changes as you change the settings above, before you save.
Use it to check that the sandbox does what you expect.

Only the options you change are added.
API keys are passed by name only, so their values never appear here, in logs or in a process list.
If a setting is not valid, a red message replaces the command and says what to fix.

## Share with collaborators through a tunnel

Section 4, **Sharing tunnel**, lets people outside your computer reach the app.
A tunnel only reaches the collaborator port, `http://127.0.0.1:5181`.
Admin and the owner page are never reachable through a tunnel.

![The Sharing tunnel section with an open tunnel](images/admin-sharing.png)

| # | Part | What it does |
| --- | --- | --- |
| 1 | Status badge | **Open** while the tunnel runs, **Closed** when it does not. |
| 2 | **Provider** | Which tunnel service to use. See the table below. |
| 3 | Provider settings | The settings for the provider you picked. Here, **Public URL** for your own tunnel. |
| 4 | Buttons | **Open tunnel** starts sharing. **Close tunnel** stops it straight away. **Sign in to provider** runs the provider's sign-in, for providers that need one. |
| 5 | **Providers on this machine** | Which tunnel programs are installed, and what each one offers. |
| 6 | Tunnel messages | What the tunnel program reported, such as the public address it opened. |

These are the providers:

| Provider | Who can connect | Settings |
| --- | --- | --- |
| **Cloudflare Tunnel (quick or named)** | Anyone with the address, unless you list emails. | See the close-up below. |
| **ngrok** | Anyone with the address, unless you set edge sign-in. | **Auth token** from your ngrok account. **Domain** for a fixed address. **Edge sign-in** makes visitors sign in with `github`, `google` or `microsoft` first. |
| **Microsoft Dev Tunnels** | You choose. | **Who may connect**: only your account, your Microsoft Entra organisation, or anyone with the address. Tick **Sign in with GitHub** to sign in with GitHub. Choose the organisation option to enter an **Organisation or tenant ID**. |
| **Tailscale Serve (your tailnet only)** | Only devices on your Tailscale network. | None. |
| **Tailscale Funnel (public)** | Anyone with the address. | None. |
| **My own tunnel or proxy** | Whatever your tunnel allows. | **Public URL** is the address people will use. Point your tunnel at `http://127.0.0.1:5181`, never at port 5180. |

### Cloudflare settings

![Close-up of the Cloudflare tunnel settings](images/zoom-tunnel-cloudflare.png)

| # | Setting | What it does |
| --- | --- | --- |
| 1 | **Allowed emails (recommended)** | Visitors must enter a one-time code sent to one of these addresses before they reach the app. They still need an invite after that. |
| 2 | **Tunnel token** | The token for a named Cloudflare tunnel. Leave it blank for a quick tunnel with a random address. |
| 3 | **Public URL of the named tunnel** | The address of your named tunnel, such as `https://review.example.com`. |
| 4 | **Providers on this machine** | Shows that `cloudflared` must be installed before this provider works. |

Tokens are passed to the tunnel program as hidden settings, never on the command line.

### Choosing a provider

Choose a provider that checks who visitors are where you can.
Good choices are:

- Tailscale Serve, so only your own devices can connect;
- Dev Tunnels limited to your account or organisation;
- or a Cloudflare tunnel with allowed emails.

Every collaborator still needs an invite on top of this.
The tunnel decides who can reach the sign-in page.
The invite decides who can sign in.

## Invite a collaborator

Section 5, **Collaborator invites**, creates invites and ends them.
Each invite signs one person in.

![The Collaborator invites section with one active invite](images/admin-invites.png)

| # | Part | What it does | Default |
| --- | --- | --- | --- |
| 1 | **Name** | Who the invite is for. It appears in the audit log and on the collaborator's page. | Blank |
| 2 | **Days** | How long the invite lasts, from 1 to 30 days. | 7 |
| 3 | **Create invite link** | Creates the invite and shows its link once. | |
| 4 | **Invite link (shown once)** | The link to send. Copy it now, because it is not shown again. | |
| 5 | Invite row | The invite's name, when it expires, how many times it was used, and when it was last used. **Revoke** ends it. | |
| 6 | **Revoke all** | Ends every invite at once. | |

To invite someone:

1. Open a tunnel first, so the link has a public address.
2. Type a **Name**.
3. Set **Days**.
4. Press **Create invite link**.
5. Copy the link and send it privately, such as in a direct message.

The secret part of the link sits after `#`.
Browsers never send that part to a server, so it stays out of tunnel and server logs.
If you lose the link, revoke the invite and create a new one.

A collaborator's session lasts up to seven days.
One invite can be signed in from up to ten browsers at once.
Revoking an invite signs out every page using it within a minute.
Closing the tunnel also stops all collaborators from reaching the app.

## Read the security audit log

Section 6, **Security audit log**, lists recent security events.
It shows sign-ins, refused requests, reviews, tunnel changes and settings changes.

![The Security audit log after setting up the app](images/admin-audit.png)

| # | Column | What it shows | Example |
| --- | --- | --- | --- |
| 1 | **Event** | What happened. | `admin.settings.save`, `admin.invite.mint`, `auth.invite.redeem`, `access.origin.rejected` |
| 2 | **Outcome** | Whether it worked. | **success**, **info**, **denied**, **failure** |
| 3 | **Actor** | Who did it. | **owner**, or the collaborator's invite name |
| 4 | **Details** | The settings, repository, address or invite involved. | `invite:e4deffd002 (Alex) expires 2026-12-13` |

The **Time** column shows when each event happened.
The badge beside the title shows how many recent events are listed.

The page only keeps the latest events.
The full log goes to the app's console output as JSON, under the `PullRequestReviewer.Audit` category.
Save that output if you need a permanent record.

Look out for **denied** events.
They show requests the app refused, such as a sign-in with a wrong invite, or a request from another site.

## Start your own reviews

Press **Review** in the page header to open the Review Studio.
The studio works the same way for you as for collaborators.
The [user guide](user-guide.md) explains each step.

![The Review Studio for the owner](images/overview-studio.png)

Three things are different for you as the owner:

- You see **Sync from GitHub**, which refreshes the list of repositories from your allowed owners.
- **Recent runs** lists every review, including those started by collaborators.
- You can stop any review, not only your own.

## Limits that protect your computer

The app sets limits so that nobody can overload your computer, even with a valid invite.
You do not need to change them.

| Limit | Value |
| --- | --- |
| Reviews running at the same time | 2. Others wait in a queue. |
| Reviews one collaborator can have waiting or running | 1 |
| Reviews all collaborators can have waiting or running | 6 |
| Reviews one collaborator can start in a day | 20 |
| Length of a posted review | 60,000 characters |
| Finished reviews kept in the run list | 50 |

A collaborator who hits a limit sees a plain message, such as "The reviewer is busy. Try again in a few minutes."

The app also checks every review before it posts it.
If the review contains text that looks like a password or token, it is not posted, and the run output says why.
