# Source control on GitHub

The mechanics of [`source-control.md`](source-control.md) on GitHub:
reaching GitHub, publishing, pull requests, review, and the repository
settings that enforce the merge rules. Read the rules first; this file only
says which commands. Tickets, the branch linked to an issue, and boards are
[`../change-tracking/github.md`](../change-tracking/github.md).

## Reaching GitHub: an MCP server if present, `gh` otherwise

Two ways an agent can act on GitHub, and the choice is made per session,
not per repository:

- **A GitHub MCP server is connected** (its tools are listed in the session)
  → prefer its tools for issues, pull requests, comments, and threads. They
  return structured data and need no shell.
- **No MCP server** → use `gh`, as in the tables below. This is the baseline
  every machine set up by the toolkit has; nothing here depends on the MCP
  server existing.

Whether to install the MCP server is the user's decision, made during machine
setup — the toolkit's local guide asks, and records the known catch (the
remote server's OAuth route does not work from Claude Code; it needs a
personal access token in a header). Never install or authenticate it
mid-task, and never mix the two routes for the same action; the confirmation
rules apply equally to both.

## Publishing a repository — the first push

Applies when a local repository has no remote yet. GitHub does **not**
push-to-create: a push to a name that does not exist fails with `Repository
not found`. The remote must exist first — and `gh` can create it from the
local tree in one step, which is also the order that avoids the classic
first-push snag (a remote initialized with a README has a commit the local
history lacks, and the push is rejected).

1. **Locally, before anything reaches GitHub:** `git init -b main`; identity
   and signing configured; the secret scan clean over the tree and, once
   committed, over the history (`gitleaks dir .`, then `gitleaks git .`); at
   least one commit on `main` — a pull request needs a base branch to exist,
   so the very first commit lands on `main` directly and everything after it
   goes through a pull request.
2. **Ask whether a remote already exists, and check rather than assume:**

       gh repo view <owner>/<name> --json isEmpty,defaultBranchRef,url

   - **Not found** → offer to create it. Same name as the local folder and
     private unless the user says otherwise:

         gh repo create <owner>/<name> --private --source . --remote origin --push

   - **Exists and empty** → add it as `origin` and push:

         git remote add origin git@github.com:<owner>/<name>.git
         git push -u origin main

   - **Exists with commits** → reconcile, never force-push. Fetch, show the
     user what is there, and with their confirmation rebase local `main` onto
     it — or merge with `--allow-unrelated-histories` when the two really are
     unrelated — then push.
3. **Check the remote URL.** `gh repo create --push` wires `origin` using the
   per-host protocol (`gh config get -h github.com git_protocol`), and a
   `gh auth refresh` can silently reset that to `https`. If the machine's
   transport is SSH (agent, signing, proxy config), the remote must be too:

       git remote get-url origin                 # want git@github.com:<owner>/<name>.git
       git remote set-url origin git@github.com:<owner>/<name>.git
       gh config set -h github.com git_protocol ssh   # the per-host value is the one gh uses; check with gh auth status

4. **Apply the repository settings** below, and verify the first commit
   reports `verified: true`.

## Pull requests

| Step | Command |
|---|---|
| open, as a draft | `gh pr create --draft --title "#<ticket> <type>(<scope>): <summary>" --body-file <file>` |
| the body | written to a file, opening with `Closes #<ticket>`, shaped as [`source-control.md`](source-control.md), *Opening a change request*, says; `.github/PULL_REQUEST_TEMPLATE.md` prefills the web form only, and a body sent with `--body-file` never passes through it |
| update the description | `gh pr edit <n> --body-file <file>` |
| ready for review | `gh pr ready <n>`, then `gh pr edit <n> --add-reviewer <login>` |
| see it whole | `gh pr view <n> --json title,body,files,reviews,comments` |

The body always goes through a file; a multi-line `--body` on the command
line gets mangled. Merging is `gh pr merge --squash` — the author's action,
after approval and green checks, never an agent's.

**The body in that file is not wrapped.** GitHub renders issue, pull-request
and comment bodies with hard line breaks on, so every newline becomes a
`<br>`. Confirmed by reading one back:

    gh api -H "Accept: application/vnd.github.html+json" repos/<owner>/<name>/pulls/<n> --jq .body_html

The rule and its reasoning are in [`source-control.md`](source-control.md),
*Opening a change request*; this is the evidence for it.

## Repository settings — once, after the repository exists on GitHub

Two of the merge rules are repository settings, not habits:

    gh repo edit --delete-branch-on-merge --enable-squash-merge \
                 --enable-merge-commit=false --enable-rebase-merge=false

- **Squash is the only merge method.** One conventional commit per PR on the
  default branch, with the PR title as its message.
- **The source branch is deleted on merge.** Branches are scaffolding; the PR
  and the ticket are the record.

The squash commit's message is a third setting, and it matters: by default
GitHub takes it from the PR title only when the PR has several commits, and
from the commit message when it has one — so a single-commit PR silently
loses the ticket-first title. Pin it:

    gh api -X PATCH repos/<owner>/<name> -f squash_merge_commit_title=PR_TITLE -f squash_merge_commit_message=PR_BODY

Apply all of this as part of repository initialization when a GitHub remote
exists, or the first time a pull request is opened. Verify:

    gh repo view --json deleteBranchOnMerge,squashMergeAllowed,mergeCommitAllowed,rebaseMergeAllowed
    gh api repos/<owner>/<name> --jq '"\(.squash_merge_commit_title) \(.squash_merge_commit_message)"'   # PR_TITLE PR_BODY

**Protect the default branch.** Nothing reaches `main` except a squash-merged
pull request: no direct push, no force-push, no deletion, every review thread
resolved. That is a repository ruleset, applied from the shipped file **after
the first push** — the first commit has to land on `main` before there is a
branch to protect:

    gh api repos/<owner>/<name>/rulesets --input .github/rulesets/protect-main.json
    gh api repos/<owner>/<name>/rulesets --jq '.[].name'     # protect-main

Zero required approvals, deliberately: a solo author cannot approve their own
pull request, and the merge is the author's after review anyway. Raise
`required_approving_review_count` when there is a team. Administrators are
not exempt — a ruleset has no "include administrators" toggle to forget;
bypass exists only for actors listed in `bypass_actors`.

**GitHub Free refuses this on a private repository** — HTTP 403, "Upgrade to
GitHub Pro or make this repository public" — and refuses the classic
branch-protection API the same way. The choice is the user's: Pro, public, or
no server-side gate. In the last case the protection is the rule (never
commit to the default branch, [`source-control.md`](source-control.md)) plus
the agent guardrails; report the branch as **unprotected**, never as
protected.

**Before a repository is made public**, for this or any other reason:
everything the host keeps of it becomes readable, not only its files.
Where `repository.publish-safe` is `false`, stop and say so: its text was
written to stay private, and
[`../security-reminders.md`](../security-reminders.md), *Names that are not
yours to publish*, says why the flag does not turn. Otherwise each of these
is held to that file as the tree is, and reported before anything is
changed:

- **Every commit the host has: its content, its message, and the name and
  address of its author and committer.** A clone does not have them all.
  The commits of every pull request stay on the host under `refs/pull/`
  after a squash and a deleted branch; seen, 128 commits in a clone and 258
  on the host. A mirror has them, in a scratch folder deleted afterwards:

      git clone --mirror <url> <scratch>
      gitleaks git <scratch> --redact
      git -C <scratch> log --all -p | grep -niE '<pattern>'
      git -C <scratch> log --all --format='%an <%ae>%n%cn <%ce>' | sort -u

  The patterns, for a path or an address and for a communication with
  another party, are those of check 5 in
  [`../../scripts/scrub.sh`](../../scripts/scrub.sh), `pattern` and
  `said`; a mirror has no working tree, so they are given to `grep` here
  and not run by the script. What is read for and not searched is
  [`../scrub.md`](../scrub.md), *Privacy*. A file since deleted is still
  there.
- **The text of every pull request, issue and comment**, review comments
  among them, **and what each said before an edit**: the host keeps every
  earlier version in the edit history, readable with the rest until that
  revision is deleted there.
- **The logs and artifacts of pipeline runs the host still keeps**, ninety
  days unless the repository's retention says otherwise: `gh run list`,
  then `gh run view <id> --log`, for a token printed unmasked or a path of
  a machine.
- **The wiki and the releases**, where it has them.
- **Whether a stranger can build it.** A package read from a registry
  that asks for a token, or a private one, fails for a visitor and for a
  pull request from a fork; where that is accepted, the `README.md` says
  what a build needs.
- **Its packages**, where it has a pipeline that publishes: they do not
  become public with it, but one it first publishes afterwards starts
  public, and one check says which, before and after.
  [`../delivery/github.md`](../delivery/github.md), *A package's
  visibility is its own*, has it.

**Where the history, or what the host keeps beside it, holds what is not
to be published**, no change to a file mends it and the repository is not
made public. It is begun again as a new one:
[`../organization/organization.md`](../organization/organization.md), *A
repository begun again*, whose steps hold under any owner.

**And once it is public:** the ruleset above is applied where the plan
refused it, and secret scanning with push protection is switched on, which
the host gives a public repository for nothing. Making it public, and
each of those settings, is the user's to do.

Verified: the shipped file was applied unchanged to a public repository and
`GET /repos/{owner}/{repo}/rules/branches/main` listed all four rules in
force (`deletion`, `non_fast_forward`, `required_linear_history`,
`pull_request` with squash as the only merge method).

## Review mechanics

The review *standard* is [`../coding/code-review.md`](../coding/code-review.md);
these are the commands its modes use here.

| Need | Command |
|---|---|
| everything about a PR | `gh pr view <n> --json title,body,baseRefName,headRefName,files,reviews,comments` |
| the diff | `gh pr diff <n>` |
| the discussion, as threads | `gh api graphql` — `pullRequest(number:) { reviewThreads(first:100) { nodes { id isResolved path line comments(first:50) { nodes { author { login } body } } } } }` |
| post a review with a body | `gh pr review <n> --comment --body-file <file>` (or `--request-changes` / `--approve` — **never `--approve` from an agent**) |
| reply in a thread | mutation `addPullRequestReviewThreadReply(input:{pullRequestReviewThreadId, body})` |
| resolve a thread | mutation `resolveReviewThread(input:{threadId})` |
| start a new thread on a line | mutation `addPullRequestReviewThread(input:{pullRequestId, path, line, body})` |

Every one of these that *writes* to GitHub — posting, replying, resolving — is
confirmed with the user first, thread by thread or as an approved batch. Print
what will be posted before posting it.
