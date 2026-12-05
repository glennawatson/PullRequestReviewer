# Admin guide

This guide is for the owner.
The owner is the person who runs PullRequestReviewer on their own computer.
It explains every part of the **Admin** page and what each option does.

If you were sent an invite link, read the [user guide](user-guide.md) instead.
To install the app, build agent images or set up containers, read the [setup guide](setup.md).

## Contents

1. [Key terms](#key-terms)
2. [Open Admin](#open-admin)
3. [Follow the setup guide](#follow-the-setup-guide)
4. [Choose what can be reviewed](#choose-what-can-be-reviewed)
5. [Pick a coding agent](#pick-a-coding-agent)
6. [Isolate each review in a sandbox](#isolate-each-review-in-a-sandbox)
7. [Share with collaborators through a tunnel](#share-with-collaborators-through-a-tunnel)
8. [Invite a collaborator](#invite-a-collaborator)
9. [Read the security audit log](#read-the-security-audit-log)
10. [Start your own reviews](#start-your-own-reviews)

## Key terms

- A **coding agent** is the AI program that reads the pull request and writes the review. PullRequestReviewer works with Claude Code (`claude`), OpenAI Codex (`codex`) and Google Antigravity (`agy`).
- A **container** is a sealed box that runs a program apart from the rest of your computer.
- The **review sandbox** is the container each review runs in. It holds one pull request and is deleted when the review ends.
- A **tunnel** is a secure link from the internet to one port on your computer. It lets someone outside your network reach the app.
- A **collaborator** is a person you invite to ask for reviews through the tunnel.
- An **invite** is a private link that signs one collaborator in.

## Open Admin

Start the app and open `http://127.0.0.1:5180/admin` in your browser.
Admin only answers on your own computer.
No tunnel can reach it, so only you can change these settings.

![The Admin page with the setup guide at the top](images/overview-admin.png)

The page header shows whether the app is shared.
**Not shared** means no tunnel is open.
**Sharing** shows the public address collaborators use.

Every change you save shows a green message at the top of the page.
Every change is also written to the [security audit log](#read-the-security-audit-log).

## Follow the setup guide

The setup guide sits at the top of Admin.
It has five steps, in the order you should do them.
Each step gets a green tick when it is done.

![The setup guide with every step ticked](images/admin-setup-guide.png)

| Step | Done when |
| --- | --- |
| Choose what can be reviewed | You have listed at least one organisation, user or repository. |
| Pick a coding agent | The agent you chose is installed, or a container image will provide it. |
| Isolate each review | **Run each review in a fresh container** is on. |
| Share with collaborators | A tunnel is open. This step is optional. |
| Invite someone | At least one invite is active. This step is optional. |

You only need the first three steps to review pull requests yourself.
The last two are for letting other people ask for reviews.

## Choose what can be reviewed

Section 1, **What can be reviewed**, sets which repositories anyone can review.
This includes you.
A repository that is not on the list cannot be reviewed, even if someone pastes its link.

![The What can be reviewed section with four repositories listed](images/admin-scope.png)

| Option | What it does |
| --- | --- |
| **Whole organisations or users** | Type a GitHub organisation or user name, such as `reactiveui`, and press **Add**. Every repository they own can be reviewed. |
| **Single repositories** | Type `owner/repo` and press **Add**. Only that repository can be reviewed. Use this when you want a short, exact list. |
| **Let collaborators review private repositories** | Off by default. When it is off, collaborators only see public repositories. When it is on, they can also review private repositories on your list. The review is posted to the pull request, where only people with access can read it. |

Press **Save** when you are done.
Press the cross on a name to remove it.

### Local clones and GitHub token

Open **Local clones and GitHub token** for two extra settings.

- **Local checkout to clone from (faster).** Enter an owner or `owner/repo`, then the folder that holds your copy of it, and press **Map**. Reviews of that repository copy from your folder instead of downloading it again. Your folder is never changed.
- **GitHub token override.** Leave this blank to use the account you signed in to with `gh auth login`. Enter a token only if you want the app to use a different GitHub account.

## Pick a coding agent

Section 2, **Coding agent**, chooses the AI that writes the review.
The agent only gets read and search tools.
It never sees your GitHub token, because the app posts the review itself.

The badge beside the title shows whether the agent is ready.
**Installed** means the agent was found on this computer.
**Container CLI found** means the container program was found, and the agent will come from the container image.
**Not found** means you still need to install the agent or the container program.

![The Coding agent section with guidance and one extra option ticked](images/admin-agent.png)

| Option | What it does |
| --- | --- |
| **Agent** | Pick Claude Code, OpenAI Codex or Google Antigravity. The hint below says how to sign in to it. |
| **Model** | Leave blank to use the agent's own default. Enter a model name to choose one. |
| **Effort** | How hard the agent thinks. Choose from **Agent default**, **Low**, **Medium**, **High**, **Extra high** or **Max**. Higher effort is slower and costs more. |
| **Time limit (min)** | The longest a review may run. The review stops when the time runs out. |
| **Review guidance** | Extra instructions added to the end of every review prompt, such as "Focus on thread safety." Only you can change this. Collaborators never see it. |
| **Fallback models** | Claude Code only. Models to try, in order, when the main model is busy. |
| **Spend limit (USD)** | Claude Code only. The most one review may spend. It only works with an API key, not a subscription. |
| **Local model** | Codex only. Run the review on a model on your own computer, so the code never leaves it. **Off** uses OpenAI. |

Press **Save agent** when you are done.

### Advanced options

Open **Advanced** for three more settings.

- **Executable path.** Leave blank to find the agent on your `PATH`. This only applies when reviews run on this computer. In the sandbox, the image's own agent runs.
- **More options.** Switches for extra agent options that are safe to use. Ticking one adds it to **Extra options**.
- **Extra options.** Any other option the agent accepts, typed as you would on the command line. Options that would loosen the agent's lockdown are refused, and the page says why.

These are the switches under **More options**:

| Agent | Option | What it does |
| --- | --- | --- |
| Claude Code | `--verbose` | Shows each step the agent takes in the live output. |
| Claude Code | `--exclude-dynamic-system-prompt-sections` | Leaves this computer's details, such as folders and git status, out of the prompt. The review only sees the pull request. |
| Codex | `--skip-git-repo-check` | Lets Codex run in a folder it does not see as a git repository. |
| Codex | `--color=never` | Removes colour codes, so the live output is plain text. |

Antigravity has no extra switches.
The full list of options that are always on, and options that are refused, is in the [setup guide](setup.md#8-how-each-container-is-locked-down).

## Isolate each review in a sandbox

Section 3, **Review sandbox**, sets where each review runs.
Turn on **Run each review in a fresh container**.
Each review then gets a new container that only sees that one pull request.
The pull request is read-only, and the container is deleted when the review ends.

You need Docker, Podman, nerdctl or Finch, and an agent image.
The [setup guide](setup.md#3-build-an-agent-image) shows how to build one.

![The Review sandbox section set to Podman, libkrun and allowed sites only](images/admin-sandbox.png)

The options are in five groups.

### 1. Container

| Option | What it does |
| --- | --- |
| **Container CLI** | The program that runs containers: `docker`, `podman`, `nerdctl` or `finch`. |
| **Agent image** | The image that holds the agent and the tools for your language. Pick one from the list or type your own. |
| **Download the image** | When to download the image. **Engine default** lets the container program decide. **Only when missing** downloads it once. **Check for updates every review** always checks. **Never (use the local image)** only uses an image already on this computer. |

### 2. Isolation

A **runtime** is the part of the container program that starts the container.
Some runtimes give the container its own kernel, so a fault inside it cannot reach your computer.

| Runtime | What it does |
| --- | --- |
| **Standard container (engine default)** | Shares your computer's kernel, like most containers. Good for most people. |
| **gVisor (runsc): user-space kernel** | Runs the agent on gVisor's own kernel. Needs Docker or rootful Podman. |
| **libkrun (krun): microVM, Podman** | Runs the container in a tiny virtual machine with its own kernel. Needs KVM and the `crun-krun` package. This is the best choice for rootless Podman. |
| **Kata Containers: lightweight VM** | Runs the container in a light virtual machine with its own kernel. Needs KVM and Kata Containers. |

Open **Other runtime** to type the name of any other runtime you have set up.
The [setup guide](setup.md#9-stronger-isolation-with-a-separate-kernel) shows how to install each one.

### 3. Network

**What the agent can reach** controls the container's network.

| Choice | What it does |
| --- | --- |
| **Only allowed sites (recommended)** | The agent can only reach the sites in `allowed-domains.txt`, such as its model and your package sites. It uses the `prr-agents` network and `prr-egress` proxy. The [setup guide](setup.md#5-limit-what-agents-can-reach) shows how to start them. |
| **Full internet** | The agent can reach any site. This is simple, but a tricked agent could send data anywhere. |
| **No network (local models only)** | No network at all. Hosted models will not work, so use a local model. |
| **My own network and proxy** | Enter the network name and proxy address you set up yourself. |

### 4. Sign-in

**Sign-in volume** is the name of a container volume that holds your agent's sign-in.
Use it to review with a subscription instead of an API key.
Sign the agent in to the volume once, as the [setup guide](setup.md#4-sign-in-your-agent) shows, then type its name here.
Leave it blank if you use an API key.

### 5. Limits

| Option | What it does |
| --- | --- |
| **Memory (MB)** | The most memory the container may use. |
| **CPUs** | How many processor cores it may use. |
| **Processes** | The most programs it may run at once. |
| **Scratch space (MB)** | Space for temporary files. It is kept in memory and deleted with the container. |

Some protections are always on and cannot be turned off.
The container's files are read-only, it has no special Linux powers, and it cannot gain more.

### Check the command

**What each review runs** shows the exact command for the next review.
It changes as you change the options above.
API keys are passed by name only, so their values never appear here.

Press **Save sandbox** when you are done.

## Share with collaborators through a tunnel

Section 4, **Sharing tunnel**, lets people outside your computer reach the app.
A tunnel only reaches the collaborator port, `http://127.0.0.1:5181`.
Admin and the owner page are never reachable through a tunnel.

![The Sharing tunnel section with an open tunnel](images/admin-sharing.png)

Pick a **Provider**:

| Provider | Who can connect | Options |
| --- | --- | --- |
| **Cloudflare Tunnel (quick or named)** | Anyone with the address, unless you list emails. | **Allowed emails** makes visitors enter a one-time code sent to one of those addresses before they reach the app. Open **Named tunnel** to use your own Cloudflare tunnel token and address. Leave the token blank for a quick tunnel with a random address. |
| **ngrok** | Anyone with the address, unless you set edge sign-in. | **Auth token** from your ngrok account. **Domain** for a fixed address. **Edge sign-in** makes visitors sign in with `github`, `google` or `microsoft` first. |
| **Microsoft Dev Tunnels** | You choose. | **Who may connect** can be only your account, your Microsoft Entra organisation, or anyone with the address. Tick **Sign in with GitHub** to sign in with a GitHub account. |
| **Tailscale Serve (your tailnet only)** | Only devices on your Tailscale network. | No extra options. |
| **Tailscale Funnel (public)** | Anyone with the address. | No extra options. |
| **My own tunnel or proxy** | Whatever your tunnel allows. | **Public URL** is the address people will use. Point your tunnel at `http://127.0.0.1:5181`, never at port 5180. |

Tokens are passed to the tunnel program as hidden settings, never on the command line.

Use the buttons below the options:

- **Open tunnel** starts sharing. The badge turns to **Open**, and the tunnel's messages appear underneath.
- **Close tunnel** stops sharing straight away.
- **Sign in to provider** runs the provider's sign-in, for providers that need one.

Open **Providers on this machine** to see which tunnel programs are installed.

Choose a provider that checks who visitors are where you can.
Good choices are Tailscale Serve, Dev Tunnels limited to your account or organisation, or a Cloudflare tunnel with allowed emails.
Every collaborator still needs an invite on top of this.

## Invite a collaborator

Section 5, **Collaborator invites**, creates invites and ends them.
Each invite signs one person in.
A session lasts up to seven days, and the invite itself lasts up to 30 days.

![The Collaborator invites section with one active invite](images/admin-invites.png)

To invite someone:

1. Open a tunnel first, so the link has a public address.
2. Type a **Name** so you know who the invite is for.
3. Set **Days**. The default is 7 and the most is 30.
4. Press **Create invite link**.
5. Copy the link under **Invite link (shown once)** and send it privately, such as in a direct message.

The link is only shown once.
If you lose it, revoke the invite and create a new one.
The secret part of the link sits after `#`.
Browsers never send that part to a server, so it stays out of tunnel and server logs.

Each invite below the form shows when it expires, how many times it was used, and when it was last used.

- Press **Revoke** to end one invite.
- Press **Revoke all** to end every invite.

Revoking signs out every page using that invite within a minute.
Closing the tunnel also stops all collaborators from reaching the app.

## Read the security audit log

Section 6, **Security audit log**, lists recent security events.
It shows sign-ins, refused requests, reviews, tunnel changes and settings changes.

![The Security audit log after setting up the app](images/admin-audit.png)

| Column | What it shows |
| --- | --- |
| **Time** | When the event happened. |
| **Event** | What happened, such as `admin.settings.save` or `admin.invite.mint`. |
| **Outcome** | **success**, **info**, or a refusal. |
| **Actor** | Who did it: **owner** or the collaborator's invite name. |
| **Details** | The settings, repository, address or invite involved. |

The page only keeps the latest events.
The full log goes to the app's console output, under the `PullRequestReviewer.Audit` category.
Save that output if you need a permanent record.

## Start your own reviews

Press **Review** in the page header to open the Review Studio.
The studio works the same way for you as for collaborators.
The [user guide](user-guide.md) explains each step.

Two things are different for you as the owner:

- You see **Sync from GitHub**, which refreshes the list of repositories from your allowed owners.
- **Recent runs** lists every review, including those started by collaborators.
