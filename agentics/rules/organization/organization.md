# Organizations

Applies when deciding whether repositories belong together under an account
of their own; when initializing the repository that holds such an account's
front page and its rules; when a repository that belongs to one is given a
name, a package, a namespace or a new component; and when a repository is
moved into one, or begun again there. This file is the rules; the mechanics
on a host are in the file beside it named for the host, for GitHub
[`github.md`](github.md).

An **organization** is the account on a host that owns a set of
repositories and is no one person's own. A host may call it a group. A
repository in it **belongs to** it, and one repository of it, **the
organization's repository**, holds what all of them share.

## When one is worth having

- **The repositories are one family**: a product and what is made with it,
  the parts of one system. The test is one sentence that says what every
  repository in it is. Where no such sentence can be written, the name of
  the organization says nothing, and the repositories stay where they are.
- **It has what an account shares between everything it owns**: a package
  registry and what is visible there by default, its limits of storage and
  of pipeline time, its members and what they may do. A family that needs
  one of these to be its own needs an organization.
- **It keeps a family apart from its owner's other work.** A visitor to a
  person's account sees everything that person keeps; a visitor to the
  organization sees the family and nothing else.
- **Not for one repository.** One repository is described by its own
  `README.md`, and an organization around it is an empty page above it.
- **It groups, and renames nothing.** A package, a namespace and a
  repository keep the names they had: what a caller has written against
  them does not change because the repository lives somewhere else. Only
  addresses change.

## The organization's repository

One repository holds the organization's **profile**, what a visitor reads
first, and its **rules**. It is recorded as `repository.role:
organization` in its `.agentics.yaml`, and there is one in an organization.

- **It is a repository of documents**, with no toolchain:
  [`../layout.md`](../layout.md), *A repository of documents*. It is
  initialized by the toolkit as any other is, and has the toolkit's rules
  as any other has.
- **It is public wherever the host shows a profile only from a public
  repository**, so `publish-safe` is `true` in it and stays so.
- **The profile says four things**: what the organization is, in the one
  sentence above; what is in it, a row for each repository or each group
  of them; what standing the work has, "unofficial" where it is made from
  another's and they have no part in it; and where to ask. It is written
  from `agentics/templates/organization-profile.md`.
- **The rules are one document**, `docs/organization.md`, written from
  `agentics/templates/organization-rules.md`. *What the organization's
  rules say*, below, has what goes in it.
- **Its name, and where in it the profile lies, are the host's**, and the
  host's file has them. A file the host reads at a path of its own stays at
  that path.

## What the organization's rules say

What only this organization decides, and nothing else. The test for the
whole document is that the next repository can be placed, and named,
without asking.

| Heading | Holds |
|---|---|
| What it is for | the sentence, and what is kept out of it on purpose |
| How its repositories are grouped | which kinds of repository there are, a collection of small things and a repository for one large thing say, what decides which a new thing goes to, and when a further group is made |
| Names | the form of a repository's name, of a package's and of a namespace's, each with one example, and what a name is never taken from |
| What may be in it | what a thing must be for it to be added: whose it is, under which terms, how complete |
| Which way dependencies point | which repositories may build on which, so that no two come to need each other |
| Adding a repository | the steps, and who decides |

- **A decision is written with its reason**, as a repository's own
  decisions are, and one that was weighed and not taken is written too:
  the next person to think of it finds it answered.
- **Nothing the toolkit already says is repeated.** How code is written,
  reviewed and delivered is the toolkit's in every repository. The
  organization's rules say what belongs in the organization and what it is
  called.
- **Nothing of a communication with another party**:
  [`../security-reminders.md`](../security-reminders.md), *Communications
  that are not yours to publish*. The document is public.
- **A name is settled before the first release under it.** A repository
  can be renamed and its old address still leads to it; a package that has
  been published under a name keeps that name for good.

## A repository that belongs to one

It refers to the organization's rules, and holds no copy of them.

- **`.agentics.yaml` names them**: `organization.name`, and
  `organization.rules`, the address of the document. Both are empty in a
  repository that belongs to none; the name stands alone where the
  organization has no such repository, and there is then no row.
- **`AGENTS.md` has a row for them, outside the block**, in the second
  table that no sync touches ([`../layout.md`](../layout.md), *The
  toolkit's rules and the repository's*):

      | Naming a repository, a package or a namespace, adding a component or a library, or judging whether something belongs here | the organization's rules, `<address>` |

- **Linked and not copied**, where the toolkit's rules are copied. The
  toolkit's are many and are needed at every step, with or without a
  network, at the version the repository was last brought to. The
  organization's are a page, needed at the few moments the row names, and
  a copy in each repository would be a copy to keep in step.
- **Where the address cannot be read, the agent says so and asks.** It
  does not place or name anything from memory of what the rules said.
- **The organization's repository itself has the row too**, with the path
  of its own document in place of the address.

## Which rule holds

Three sources may speak of one thing: the toolkit, the organization, and
the repository's own rules. Nothing reads all three and reconciles them,
so which holds is declared, as it is between the toolkit and a repository
([`../layout.md`](../layout.md), *Precedence*):

- **The organization's rules say what the toolkit leaves open**: which
  names, which grouping, what may be added. Where the toolkit leaves a
  choice to the repository, the organization may make it for all of its
  repositories, and its document says that it does.
- **They add to the toolkit's rules for what is fit to publish, and take
  nothing from them.** What
  [`../security-reminders.md`](../security-reminders.md) forbids is
  forbidden in every organization.
- **A repository that departs from its organization's rules says so**, in
  a rule of its own that names the heading it departs from and why. An
  exception that is written is a decision; one that is not is drift, and a
  scrub of the organization's repository cannot see it.

## A repository moved into one

Moving keeps what the repository is and changes where it is. Before it,
know what does not go with it; the host's file has each as that host
behaves.

- **Its history, its change requests and tickets, and its settings go with
  it**, and the old address leads to the new one for as long as nothing
  else takes the old name.
- **Its packages do not.** A package belongs to the account it was
  published under. After the move the pipeline publishes to the
  organization's registry, where each package is made anew; those of the
  former owner stay where they were, and whoever reads them is pointed at
  the new ones.
- **Leave to read a package is given again**, for each repository whose
  pipeline restores one, on the new package.
- **What a new package may be seen by is checked before the first
  publication, and again after it.** The organization's default is set
  first, and is not trusted: every package is listed with its visibility
  as soon as the first deploy has run
  ([`../delivery/delivery.md`](../delivery/delivery.md), *Two registries,
  one kind each*). Changing a package's visibility is its owner's to do.
- **Addresses written in files are changed in one change request** after
  the move: links, a status badge, what a package says of where it comes
  from. The old address still leads there, and nothing should come to
  depend on that.
- **It then says where it belongs**, in the change request that changes
  the addresses: the two settings and the row of *A repository that
  belongs to one*, and a line in its `README.md`. Its row in the
  organization's profile is a change to the organization's repository.
- **In order**: the organization's default for packages; the move; the
  addresses, and where it belongs; the first deploy, watched; the list of
  packages. A
  repository that reads the moved one's packages follows, with the new
  registry's address and its lock files written again.

## A repository begun again

A repository whose history holds what is not to be published is not made
public, and rewriting its history does not make it fit to be: what a host
has once been given, commits it keeps for its change requests and the text
of those requests among it, stays reachable. It is begun again as a new
repository, which is also the only way `publish-safe` goes from `false` to
`true` ([`../security-reminders.md`](../security-reminders.md)).

- **The new repository starts from the tree of the old one's default
  branch, as one commit.** Nothing of the old history, of its change
  requests or of its pipeline's logs is carried over, and no text of them
  is copied into the new one, a commit message least of all.
- **The tree is compared before it is committed**, file for file, with
  what the old repository tracks. A tree taken out of a repository by an
  export may lack what the repository marks as not exported, its ignore
  rules among it, and a tree without its ignore rules stages what was
  never tracked: downloads, local settings, build output.
- **It is swept before the first push**, as a repository is before it is
  made public ([`../scrub.md`](../scrub.md), *Privacy*): the tree is now
  all there is, so the sweep of the tree is the whole of it.
- **The pipeline that publishes is not in the first commit.** A first push
  to the default branch would deploy at once
  ([`../delivery/delivery.md`](../delivery/delivery.md)); it is the first
  change request.
- **It is made private, and public only after a first deploy**, where it
  has a package that is to stay private: a package first published from a
  public repository may start public.
- **It says where it belongs from its first commit**: the settings, the
  row and the line, as a repository moved in has them. Its row in the
  organization's profile follows when it is public.
- **The old repository is renamed and archived, and stays private.** It is
  the record of what was, for its owner. Its name tells it from the new
  one, with the date it was set aside.

## Review

| Finding | Rule |
|---|---|
| a repository, a package or a namespace named otherwise than its organization's rules say, with no written exception | *A repository that belongs to one*, *Which rule holds* |
| the organization's rules copied into a repository | *A repository that belongs to one* |
| `organization.rules` naming a document that is not there | *A repository that belongs to one* |
| an organization's rule that repeats or loosens a toolkit rule | *What the organization's rules say*, *Which rule holds* |
| a repository moved, and an address in its files still the old one | *A repository moved into one* |
| a package public after a move or a first publication, where it was meant private | *A repository moved into one* |
| text of an old repository's commits or change requests in the one begun again | *A repository begun again* |
