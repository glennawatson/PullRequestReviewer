# User guide

This guide shows how to ask for an AI review of a GitHub pull request in the Review Studio.
It is for collaborators who were sent an invite link.
It also works for the owner, who runs the app on their own computer.

The owner sets up the app in Admin.
That is covered in the [admin guide](admin-guide.md).

## Contents

1. [Key terms](#key-terms)
2. [Sign in with your invite](#sign-in-with-your-invite)
3. [The Review Studio](#the-review-studio)
4. [Find a repository](#find-a-repository)
5. [Choose a pull request](#choose-a-pull-request)
6. [Watch the review](#watch-the-review)
7. [Sign out](#sign-out)
8. [What you can and cannot do](#what-you-can-and-cannot-do)
9. [If something goes wrong](#if-something-goes-wrong)

## Key terms

- The **owner** is the person who runs PullRequestReviewer and sent you the invite.
- A **collaborator** is a person the owner invited. If you were sent a link, you are a collaborator.
- An **invite** is the private link that signs you in.
- A **coding agent** is the AI program that reads the pull request and writes the review.
- A **review** is the comment the coding agent writes. The app posts it on the pull request in GitHub.

## Sign in with your invite

Open the invite link the owner sent you.
The app signs you in by itself and opens the Review Studio.
You do not need a GitHub account or a password.

If the link does not sign you in, open the address without the part after `#`.
You will see the sign-in page.

![The collaborator sign-in page](images/collaborator-sign-in.png)

Paste the invite token into **Invite token** and press **Sign in**.
The token is the part of the link after `#`, starting with `prr_`.

Keep the link private.
Anyone who has it can sign in as you until it expires or the owner revokes it.

Your session lasts up to seven days.
It ends sooner if the owner revokes your invite or closes the tunnel.

## The Review Studio

The Review Studio has three steps, from left to right.

![The Review Studio for a signed-in collaborator](images/collaborator-studio.png)

The page header shows two things:

- **Sharing** and the address you are using. This shows the owner's tunnel is open.
- **Signed in as** and the name the owner gave your invite.

Messages about what the app is doing appear in a bar above the three steps.

## Find a repository

Step 1, **Find a repository**, lists the repositories the owner lets you review.
Press a repository to list its open pull requests.

Use the search box to narrow the list.
Type part of a name, such as `refit`.

You can also skip the list.
Paste a pull request into the search box in any of these forms:

- `owner/repo#42`
- `https://github.com/owner/repo/pull/42`

The box below the search then shows **Ready to review** with the pull request it found.
You can go straight to **Start review**.

If the owner allowed whole organisations, buttons for each one appear above the list.
Press one to show only that organisation's repositories.

## Choose a pull request

Step 2, **Choose a pull request**, shows the open pull requests in the repository you picked.
The badge beside the title shows which coding agent will write the review, such as **Claude Code**.

Each pull request shows its number, title, author and branches.
A **Draft** badge marks pull requests that are not ready yet.

To pick one, either:

- press it in the list, or
- type its number in **PR Number**.

Then press **Start review**.
The button stays grey until you have picked a pull request.

**Your runs** lists the reviews you started, newest first.
Press one to see its output again.
The owner sees every review here, under **Recent runs**.

## Watch the review

Step 3, **Live output**, shows the coding agent's progress as it works.
The badge above it shows the pull request and the review's status.

Each review runs in its own sealed space on the owner's computer.
The coding agent can read the pull request but cannot change it.
When the review ends, the app deletes everything it copied.

A review usually takes a few minutes.
When it is done, a green bar appears: **Review posted. Open it on GitHub →**.
Press it to read the review on the pull request.

The review is a comment.
It never approves the pull request or asks for changes.
Read it as advice from a careful reviewer, and check anything that matters.

## Sign out

Press **Sign out** in the page header.
This ends your session in this browser.
You can sign in again with the same link until it expires or is revoked.

## What you can and cannot do

| You can | You cannot |
| --- | --- |
| Review pull requests in repositories the owner allowed. | Review repositories the owner did not allow. |
| See the reviews you started. | See reviews other people started. |
| Paste any allowed pull request by link or number. | Open Admin or change any setting. |
| Use the owner's coding agent and sandbox rules. | See the owner's accounts, keys, files or review guidance. |

Private repositories are hidden from collaborators unless the owner turns them on.

## If something goes wrong

| What you see | What it means | What to do |
| --- | --- | --- |
| **Your session has ended** | The owner revoked your invite, or your session expired. | Reload the page. If that does not work, ask the owner for a new invite link. |
| The page does not load | The owner closed the tunnel or turned off their computer. | Ask the owner to open the tunnel again. |
| **No repositories listed** | The owner has not allowed any repositories you can see. | Paste `owner/repo#number` if you know it is allowed, or ask the owner. |
| **Start review** stays grey | No pull request is picked yet. | Press a pull request, or type its number. |
| A red message about the repository | That repository is not on the owner's list. | Ask the owner to add it. |
| The review stops early | The review hit the owner's time limit, or the agent failed. | Read the live output for the reason, then try again or tell the owner. |
