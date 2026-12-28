# Security & privacy reminders

A checklist for any repository that may be pushed to a remote, public or private.

These are **reminders, not enforcement**. Nothing here blocks anything. Adopting
them — and deciding which to make mandatory — is the consuming project's call.
*Turning reminders into gates*, near the end, covers making the ones that matter enforceable.

Cheapest time to act on all of this is before the first push. Most items become
a history rewrite afterwards.

## What must not land in a tracked file

Applies to code, comments, docs, config, tests, fixtures, and commit messages
alike — including example and placeholder values, which get copied verbatim far
more often than people expect.

- **Machine-specific paths.** Absolute paths naming a drive, a home directory, or
  a developer's folder layout. They break for everyone else and reveal the
  author's environment. Use relative paths, environment variables, or a
  documented placeholder; an example is a neutral one, `C:/work/x`, never a
  path of the author's. Absolute paths are free on the machine itself, in
  commands, scratch files and local settings; it is what is committed or
  published that is held to this. A path every machine has, a system folder,
  a tool's install location or `/tmp`, is no machine's, and stands where an
  instruction needs it.
- **Personal information.** Real names, email addresses, usernames, hostnames,
  internal domain names.
- **Credentials.** Tokens, API keys, connection strings, passwords. A secret
  committed once is compromised, even if the next commit removes it — it stays
  in history and in every clone and fork. A test of code that *handles*
  credentials still needs a value: use one that says what it is, `some-user`
  and `some-password`, never one shaped like a real secret and never a
  well-known joke password, which a reader and a scanner both have to stop
  and judge.
- **Internal identifiers.** Ticket URLs, internal hostnames, account numbers, and
  similar, where the repo may be public.

If a real path or identifier is genuinely needed to run something, put it in a
gitignored local config file and reference that file instead. Commit a
`.example` version with placeholder values.

## Names that are not yours to publish

Governed by `repository.publish-safe` in `.agentics.yaml`, default `true`.

When it is `true`, everything that leaves the machine — code, comments,
documents, examples, commit messages, issue and pull-request titles and bodies,
review comments — refers to other repositories, projects, customers, systems,
and people **by role, never by name**: "the standalone reference repository",
"the upstream service", "the customer". Examples use `Contoso`. The context an
agent works in is full of such names, and they land in a pull-request body
without anyone deciding to publish them.

**The test for a name is whether it is already here.** A name that appears in
this repository's tracked files was published deliberately and is free to use;
one that does not is treated as internal:

    git grep -il '<name>' -- . ':!node_modules'      # any hit: already published

That needs no list of internal terms. A list would itself be the most
concentrated internal information in the repository, and could never be
committed. The test is best effort by nature — a paraphrase carries no name to
check — and the draft pull request is the backstop.

When it is `false`, the repository will never be public, and its text may name
internal things freely. **It governs names, and the communications of the
next section, and nothing else.** Everything in the section above — paths,
personal information, credentials, internal identifiers — is never allowed
in either setting.

**The flag is one-way.** `true` can become `false` at any time; nothing is
lost by relaxing. `false` becomes `true` only for a new repository: the history
already holds what it holds, and editing a value does not remove it. How one
is begun again:
[`organization/organization.md`](organization/organization.md), *A
repository begun again*.

### A role, a name, and which is used

A role and a name answer two questions. A role says what a thing is to
the work; a name says which thing was seen. The rule above is for what
is internal. A repository that sets its work beside products anyone can
get, a compiler, a library, a runtime, needs both words, and a way to
tell which a sentence wants.

| What is spoken of | Called | |
|---|---|---|
| what has a part in how the work is done: the one a result is held to | by its role, "the reference compiler" | said once, in its row as the list below has it, with its name where the name may be used |
| a product anyone can get, in a sentence that says what it was seen to do | by its name, and its version where the sentence is of a run | on the owner's word for that product, the first time |
| what may not be named: by its terms, because it is internal, or because the owner keeps it out | by a role alone | one a reader cannot work the name out from |

- **The test above still stands**: a name that is in the tracked files
  was published deliberately and is free to use, a package, a tool or a
  host among them, and needs no row. What follows is for a name that is
  not there yet.
- **A role is the default for a name that is not yet tracked.** It is
  called by what it is, a role or a kind, and the owner is asked before
  its name is written the first time. That a product is well known is
  no answer: the question is one line, and the decision is the owner's.
- **A role has one holder and is not given to another in passing.**
  Where a passage sets the work against something else, that thing is
  named, or the passage says at its head what it holds the role for
  there.
- **No role by count.** "The second" and "a third" say nothing of what a
  thing is. Where two are told apart and may not be named, each is
  called by its kind, "a commercial compiler", "one of another family".
  Where a kind would give the name away, the comparison is not written.
- **What stands behind a role that may not be named is in no tracked
  file**, as the test above has it for a list of internal terms. It is
  kept by the owner or in an agent's local notes.
- **What is said of a named product is what it was seen to do, or what
  its maker published**, with where: never what its maker thinks, means
  or will do. *Communications that are not yours to publish*, below, has
  the rest.
- **Whether a measurement of a product may be published is a question
  of its own**, asked of its terms, which may let a product be named
  and still restrict what is published of how fast it is. A product
  that may not be named has no measurement published either.
- **A product the work is set beside, or held to, has a row**: what it
  is called, what it is to the work, how what is said of it is known,
  run as a program or read as published, and whether measurements of it
  are published. A dependency, a tool or a host that is only used has
  none. The rows are in the glossary where the repository has one, and
  in its own rules where it has not.

## Communications that are not yours to publish

Governed by `repository.publish-safe` as names are. When it is `true`,
nothing that leaves the machine carries a communication with another party,
a licensor, another project's maintainers, a vendor, a customer: **not what
was written or said, not what came of it, and not that it took place.**
That is code, comments, documents, commit messages, and the titles and
bodies of tickets, change requests and review comments.

- **What the party publishes is not a communication.** Its terms, its
  documentation, a thread anyone can read: cite it, with where it is, so
  that a reader can check it. **The test for a sentence about another party
  is whether a stranger can check it against something that party
  publishes.** Where one cannot, it is not written.
- **No stance is given to a party that it has not published.** "Approved",
  "cleared", "endorsed", "settled with them", "confirmed by them" and "they
  agreed" each say the party stands behind the work. Where what it
  publishes gives the work a standing, "unofficial" for one, that is the
  word used. Saying that the work is not the party's, and is not
  supported, reviewed or endorsed by it, is the repository speaking of
  itself, and is always allowed.
- **The repository's own decisions and reasons are recorded in full**,
  interim ones and those given up among them. "Published on this reading
  of these terms" is the owner's decision, and no communication.
- **Nothing is denied either.** No text says there was none.
- **What an agent is told so that it can work is not thereby something to
  write.** The background of a decision, given in a conversation, stays
  there. It reaches a commit message or a change request the way a name
  does, without anyone deciding to publish it.
- **The owner may lift it, for one detail in one place, by saying so.**
  Being told the background is not that, and one detail allowed is not the
  next. What is then written gives the party no more than it said.
- **The repository holds the result, and nothing of how it came about.**
  That the owner allowed a detail is kept outside the repository, by the
  owner or in an agent's local notes, as what may be written and where,
  and never in a tracked file, a commit message or on the host. Where
  those notes are absent, on another machine or with another tool, the
  default holds.

## Commit identity

Git writes an author identity into every commit object, and it is immutable.
This one is easy to miss because **git does not refuse to commit when identity
is unset** — it silently derives one from the machine, typically
`<local-username>@<hostname>`, and bakes that into the history.

Check what will actually be used, from inside the repo:

    git var GIT_AUTHOR_IDENT

If that shows a machine-derived value, set an identity deliberately before
committing. On GitHub, the `ID+username@users.noreply.github.com` form keeps a
real address private while still linking commits to the account; the numeric ID
is on the account's email settings page. The bare `username@users.noreply...`
form is legacy and does not reliably link.

Audit what history already contains before a first push:

    git log --all --format='%an <%ae>' | sort -u

Cloned repos will legitimately list upstream contributors. What matters is
whether *your* commits carry something you didn't intend to publish.

## Tooling that adds its own metadata

AI coding tools, IDEs, and CI systems may append trailers to commit messages or
PR bodies. Some embed session URLs, account identifiers, or machine details.

Check what your tools add, and configure them if the metadata is more than you
want public. This is separate from the content rules above — the tool adds it
after you write the message, so reviewing your own text is not enough.

## Turning reminders into gates

A checklist depends on everyone remembering. These do not:

- **`.gitignore`** — local config, environment files, credential stores, editor
  and OS cruft. Add entries *before* the files exist; ignoring a file that is
  already tracked has no effect.
- **Secret scanning in pre-commit** — `gitleaks` or `trufflehog` as a hook
  blocks the commit rather than reporting it later. Run the same scan in CI so
  it cannot be bypassed with `--no-verify`. A machine-wide gitleaks hook, with
  the checks that prove it is actually active, is in the toolkit's
  `machine/gitleaks.md`.
- **Platform push protection** — GitHub's secret scanning push protection
  rejects pushes containing recognized credential formats. GitHub also offers a
  per-account setting to block command-line pushes that would expose a real
  email address, which catches identity misconfiguration on a new machine or in
  a repo with a local override.
- **`git secrets`-style path checks** — a hook rejecting absolute-path patterns
  is straightforward to write and catches the most common portability leak.

## If something has already been pushed

Treat a pushed secret as compromised and **rotate it first**. Removing it from
history does not un-publish it: it may already exist in forks, clones, CI logs,
and platform caches.

Only after rotating is it worth rewriting history, and be aware that a rewrite
changes every downstream commit hash and requires a force-push plus coordination
with anyone who has cloned the repository.
