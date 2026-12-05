# User guide

This guide shows how to ask for an AI review of a GitHub pull request in the Review Studio.
It is for collaborators who were sent an invite link.
It also works for the owner, who runs the app on their own computer.

The owner sets up the app in Admin.
That is covered in the [admin guide](admin-guide.md).

## How to read the screenshots

Dark labels with a pointer show what to do at each step.
Blue rings with a number mark parts of the page, and the number matches the row with that number in the table below the picture.
Pictures marked **Close-up** are zoomed in on one small part of the page.

## Contents

1. [Key terms](#key-terms)
2. [Sign in with your invite](#sign-in-with-your-invite)
3. [The page header](#the-page-header)
4. [The Review Studio](#the-review-studio)
5. [Find a repository](#find-a-repository)
6. [Choose a pull request](#choose-a-pull-request)
7. [Watch the review](#watch-the-review)
8. [Your runs](#your-runs)
9. [Sign out](#sign-out)
10. [What you can and cannot do](#what-you-can-and-cannot-do)
11. [Why it is safe to ask for a review](#why-it-is-safe-to-ask-for-a-review)
12. [If something goes wrong](#if-something-goes-wrong)

## Key terms

These words have a fixed meaning in this guide.

- The **owner** is the person who runs PullRequestReviewer and sent you the invite.
- A **collaborator** is a person the owner invited. If you were sent a link, you are a collaborator.
- An **invite** is the private link that signs you in.
- A **coding agent** is the AI program that reads the pull request and writes the review.
- A **review** is the comment the coding agent writes. The app posts it on the pull request in GitHub.
- A **run** is one attempt to review one pull request. You can watch a run while it works.

## Sign in with your invite

Open the invite link the owner sent you.
The app signs you in by itself and opens the Review Studio.
You do not need a GitHub account or a password.

If the link does not sign you in, open the address without the part after `#`.
You will see the sign-in page.

![The collaborator sign-in page](images/collaborator-sign-in.png)

1. Copy the part of your link after `#`. It starts with `prr_`. This is your invite token.
2. Paste it into **Invite token**.
3. Press **Sign in**.

Keep the link private.
Anyone who has it can sign in as you until it expires or the owner revokes it.

Your session lasts up to seven days.
It ends sooner if the owner revokes your invite or closes the tunnel.
After that, ask the owner for a new link.

## The page header

The header shows who you are signed in as.

![Close-up of the collaborator page header](images/zoom-header-guest.png)

| # | Part | What it shows |
| --- | --- | --- |
| 1 | Sharing status | **Sharing** and the address you are using. It shows the owner's tunnel is open. |
| 2 | **Signed in as** | The name the owner gave your invite. Your reviews are listed under this name. |
| 3 | **Sign out** | Ends your session in this browser. |

## The Review Studio

The Review Studio has three steps, from left to right.
The labels in the picture show what to do at each one.

![The Review Studio for a signed-in collaborator](images/collaborator-studio.png)

1. **Find a repository.** Pick a repository, or paste a pull request link.
2. **Choose a pull request.** Pick an open pull request, then press **Start review**.
3. **Live output.** Watch the coding agent work.

Messages about what the app is doing appear in a bar above the three steps.
A blue bar is information, such as how many pull requests were found.
A red bar is a problem, and it says what went wrong.

## Find a repository

Step 1, **Find a repository**, lists the repositories the owner lets you review.
Press a repository to list its open pull requests.

Use the search box to narrow the list.
Type part of a name, such as `refit`.

You can also skip the list and paste a pull request into the search box.

![Close-up of a pull request pasted into the search box](images/zoom-direct-target.png)

| # | Part | What it does |
| --- | --- | --- |
| 1 | Search box | Accepts a repository name, `owner/repo#42`, or a link such as `https://github.com/owner/repo/pull/42`. |
| 2 | **Ready to review** | Shows the pull request the app found in what you pasted. Press **Start review** to review it straight away. |

If **Ready to review** does not appear, check the spelling and the number.
The pull request must be in a repository the owner allowed.

If the owner allowed whole organisations, a button for each one appears above the list.
Press one to show only that organisation's repositories.
Press **All Owners** to show them all again.

## Choose a pull request

Step 2, **Choose a pull request**, shows the open pull requests in the repository you picked.
The badge beside the title shows which coding agent will write the review, such as **Claude Code**.
The owner chooses the agent.

Each pull request shows:

- its number and title;
- who opened it;
- and which branch it merges into which, such as `fix → main`.

A **Draft** badge marks pull requests that are not ready yet.
You can still review a draft.

To pick a pull request, either:

- press it in the list, or
- type its number in **PR Number**.

Then press **Start review**.
The button stays grey until you have picked a pull request.

## Watch the review

Step 3, **Live output**, shows the coding agent's progress as it works.
The badge above it shows the pull request and the run's status.

| Status | What it means |
| --- | --- |
| **Queued** | The run is waiting for a free slot. The owner's computer runs two reviews at a time. |
| **Running** | The coding agent is reading the pull request. |
| **Completed** | The review was posted. |
| **Failed** | The review could not be finished. The output says why. |
| **Canceled** | Someone pressed **Stop**. |

A review usually takes a few minutes.
When it is done, a green bar appears: **Review posted. Open it on GitHub →**.
Press it to read the review on the pull request.

The review is a comment.
It never approves the pull request or asks for changes.
Read it as advice from a careful reviewer, and check anything that matters.

## Your runs

**Your runs** sits below **Start review**.
It lists the reviews you started, newest first.

Each row shows the pull request, your name, the coding agent and the status.
Press a row to see its output again in **Live output**.
Press **Stop** on a queued or running review to cancel it.
Nothing is posted for a canceled review.

You can have one review waiting or running at a time.
Wait for it to finish before you start another.

## Sign out

Press **Sign out** in the page header.
This ends your session in this browser.
You can sign in again with the same link until it expires or is revoked.

## What you can and cannot do

| You can | You cannot |
| --- | --- |
| Review pull requests in repositories the owner allowed. | Review repositories the owner did not allow. |
| See and stop the reviews you started. | See or stop reviews other people started. |
| Paste any allowed pull request by link or number. | Open Admin or change any setting. |
| Use the owner's coding agent and sandbox rules. | See the owner's accounts, keys, files or review guidance. |
| Start up to 20 reviews a day. | Run more than one review at a time. |

Private repositories are hidden from collaborators unless the owner turns them on.

## Why it is safe to ask for a review

You do not need to trust the pull request, and the owner does not need to trust it either.

- Each review runs in a fresh, sealed space that only holds that one pull request.
- The coding agent can read the code but cannot change it, run it, or push anything.
- The agent never sees the owner's GitHub token, so it cannot post or change anything on GitHub itself.
- The app checks the review before posting it, and refuses to post anything that looks like a password or token.
- Everything you do is written to the owner's audit log, under your invite name.

## If something goes wrong

| What you see | What it means | What to do |
| --- | --- | --- |
| **Your session has ended** | The owner revoked your invite, or your session expired. | Reload the page. If that does not work, ask the owner for a new invite link. |
| **That invite is invalid, expired or has been revoked** | The token is wrong, expired or revoked. | Copy the whole link again, or ask the owner for a new one. |
| The page does not load | The owner closed the tunnel or turned off their computer. | Ask the owner to open the tunnel again. |
| **No repositories listed** | The owner has not allowed any repositories you can see. | Paste `owner/repo#number` if you know it is allowed, or ask the owner. |
| **Start review** stays grey | No pull request is picked yet. | Press a pull request, or type its number. |
| A red message about the repository | That repository is not on the owner's list, or it is private. | Ask the owner to add it. |
| **You already have a review in progress** | Your last review has not finished. | Wait for it, or press **Stop** on it. |
| **The reviewer is busy** | Many collaborators are using the app. | Try again in a few minutes. |
| **You have reached today's review limit** | You started 20 reviews today. | Try again tomorrow. |
| The review stops early | It hit the owner's time limit, or the agent failed. | Read the live output for the reason, then try again or tell the owner. |
| **The review was not posted because it contains text that looks like a credential** | The safety check stopped the review. | Tell the owner. Nothing was posted. |
