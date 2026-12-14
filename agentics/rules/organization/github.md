# Organizations on GitHub

The mechanics of [`organization.md`](organization.md) on GitHub: an
organization is a GitHub organization, and its repository is the one named
`.github`.

**An owner is an organization or a personal account**, and one call says
which, with `Organization` or `User`:

    gh api users/<owner> --jq .type

The owner of a repository is the first part of its remote's address.

Verified on an organization under the Free plan: a public repository
transferred into it from a personal account, with its history, its pull
requests and its settings; the old address leading to the new one; its
workflow's run number going on from where it was; its packages made anew
in the organization's registry by the first deploy, each private with the
organization set to make them so; a member's token reading them; a second
repository begun again there as one commit, deploying a package while
private and made public afterwards, its package staying private; and the
organization's repository, `.github`, initialized as
[`organization.md`](organization.md) has it and made public, its
`profile/README.md` shown on the organization's front page to a visitor
who is not signed in, with the whole address in it leading to the rules.
**Not yet verified:** a file of `.github` serving as the default of a
repository that has none, which is here as the host documents it; a
transfer between two organizations; a private repository transferred.

## The organization's repository is `.github`

A repository of that name in an organization is read by the host
([organization profile](https://docs.github.com/en/organizations/collaborating-with-groups-in-organizations/customizing-your-organizations-profile),
[default community health files](https://docs.github.com/en/communities/setting-up-your-project-for-healthy-contributions/creating-a-default-community-health-file)):

- **`profile/README.md` in it is shown on the organization's front page.**
  That is where the profile of [`organization.md`](organization.md) is
  written, and not at the repository's root, whose `README.md` describes
  the repository itself.
- **It is public**, or neither that page nor the defaults below take
  effect.
- **Some files in it are defaults for every repository of the
  organization** that has none of its own: a contributing guide, a code of
  conduct, a security policy, issue and pull-request templates, each at
  the root, in `docs/` or in `.github/`. So a file of one of those names
  is put there on purpose, for all of them, and never as that
  repository's own: its own pull-request template, which the toolkit
  ships, serves the organization's repositories that have none. `AGENTS.md`,
  `README.md` and a licence are not among them.
- **The rules, `docs/organization.md`, are an ordinary file there**, and
  a repository that belongs to the organization names them by their
  address on the default branch,
  `https://github.com/<organization>/.github/blob/main/docs/organization.md`.
- **A link in the profile is a whole address.** The page is shown outside
  the repository, so a link relative to the file is not relied on.
- **A page for members alone** is `profile/README.md` in a private
  repository named `.github-private`. Nothing here needs one.

A personal account has the defaults too, from a `.github` repository of
its own, and its profile from a repository named as the account is; it has
no rules of an organization to hold.

## Moving a repository in

    gh api -X POST repos/<owner>/<name>/transfer -f new_owner=<organization>
    git remote set-url origin git@github.com:<organization>/<name>.git

Whoever runs the first owns the repository and may create repositories in
the organization. It answers at once, with the old name, and the
repository is at the new one some seconds later:
`gh api repos/<organization>/<name> --jq .full_name`.

- **Before it**: no pull request open that is about to be merged, and no
  run in progress. The organization's setting for what a new package may
  be seen by, *Settings*, *Packages*, is the owner's to set; no command
  reads it.
- **What came with it, seen**: commits, branches, pull requests with their
  numbers, topics, the description, the merge settings, the ruleset, and
  the workflows' run numbers, so a version made from one goes on from the
  last.
- **What did not**: packages, which stay under the former owner and are
  made anew by the next deploy, since the workflow publishes to
  `nuget.pkg.github.com/<owner of the repository>`; and with them each
  package's *Manage Actions access*, which is given again on the new
  package ([`../delivery/github.md`](../delivery/github.md), *When a
  package is first published*).
- **Secret scanning and push protection are looked at again** on the
  moved repository, and switched on where they are off:
  [`../source-control/github.md`](../source-control/github.md),
  *Repository settings — once, after the repository exists on GitHub*.
- **The check after the first deploy**, every line to end in `private`
  where the packages are meant to be:

      gh api --paginate "orgs/<organization>/packages?package_type=nuget" \
        --jq '.[] | "\(.name) \(.visibility) \(.repository.full_name)"'

  One that does not is told to the owner at once, with its settings page,
  `https://github.com/orgs/<organization>/packages/nuget/<package>/settings`.
  No agent changes it.
- **The old address** goes on leading to the repository, for the web, for
  git and for the API, until a repository of that name is made under the
  former owner. A registry's address does not: the former owner's keeps
  serving what was published there.
- **A developer's machine** reads the organization's packages with the
  token it has, where its owner is a member; the address in the two files
  git ignores is the organization's
  ([`../delivery/github.md`](../delivery/github.md), *Reading a package*).

## A repository begun again

The new one, private first, with the old one's description and topics
copied by hand and the merge settings of
[`../source-control/github.md`](../source-control/github.md):

    gh repo create <organization>/<name> --private --description "<text>" --disable-wiki

- **The tree, compared.** `git archive` leaves out what `.gitattributes`
  marks `export-ignore`; where `.gitignore` and `.gitattributes` are so
  marked, they are taken with `git show <branch>:<file>` and written
  beside the rest before anything is staged. Then the list of what is
  staged is set beside the old repository's, and the two differ only by
  what was changed on purpose:

      git -C <old> ls-files | sort > old.txt
      git diff --cached --name-only | sort > new.txt
      diff old.txt new.txt

- **Its pull requests start again at 1, and so do its workflows' run
  numbers.** A version made from a run number is lower than the last the
  old repository published; where the old packages are left behind under
  another owner, nothing compares the two.
- **Making it public**, after the first deploy:

      gh repo edit <organization>/<name> --visibility public --accept-visibility-change-consequences

  then the ruleset and secret scanning, which a private repository under
  the Free plan could not have, and the list of packages once more. Seen:
  in the seconds after the change the ruleset was refused, *Repository has
  been locked*, and taken when asked again; the refusal is waited out and
  is no answer.
- **The old one**, renamed for the day it was set aside and archived:

      gh api -X PATCH repos/<owner>/<name> -f name=<name>-archive-<yyyymmdd>
      gh api -X PATCH repos/<owner>/<name>-archive-<yyyymmdd> -F archived=true

  Its address then no longer leads to the new repository, which has the
  name under another owner: a link to it from elsewhere is changed, and
  not left to a redirect.
