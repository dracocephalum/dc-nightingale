# Delivery

Applies when giving a repository a version of its own, adding or changing a
pipeline, publishing a package, changing a version number, or referring to a
package this organization builds. This file is the rules; the mechanics of
one toolchain and of one host are in the files the
[Toolchains](#toolchains) and [Hosts](#hosts) sections name.

A repository starts with none of this. It builds with the version its
toolchain gives a build that was told none, and nothing builds it but its
developers. That is a complete state, not an unfinished one: what follows is
adopted when there is first something to publish, by the steps under
[Adopting it](#adopting-it), and not before.

## The version is in the code

A file at the repository root holds one number, and every package built
beneath the file takes it. Which file it is, is the toolchain's to say, and
[Toolchains](#toolchains) names where. The number has three parts:

| Part | Raised for |
|---|---|
| major | a change that breaks a caller, a major dependency replaced among them |
| minor | a change that does not |
| patch | a fix |

**Below 1.0.0 nothing is promised yet.** A break raises the minor there
and anything else the patch. 1.0.0 is a decision, taken when what a caller
sees is meant to stay, and no change forces it.

**It is always the next release's number.** A release publishes the number
as it stands, so the change that follows a release raises it, to the least
the next could be: the next patch. A change that needs more raises it
further, itself. Left alone, the builds after a release carry the released
number with a label, and sort below the release they came after.

**Raising it is an ordinary change**, reviewed like any other, and the only
edit a version ever gets. Nothing writes to the file during a build, and
nothing works the number out: what is compared, below, says only that it
is too low.

**A component versioned apart carries a version file of its own**, in its
folder, found before the root's. Packages of one component always share a
number, which is what *build and version together* means in
[`../layout.md`](../layout.md); a package that needs its own number is a
component of its own. Start with the root file alone.

## The number is checked against the last release

The file names a second thing beside the number: the baseline, which is
the last release without a label. A build that packs compares what each
package offers a caller with what the baseline offered, and refuses a
number too low for the difference:

| The number is | A break needs | An addition needs |
|---|---|---|
| 1.0.0 or above | a new major | a new minor |
| below 1.0.0 | a new minor | nothing |

- **It is refused in the change that makes the difference.** The change
  request that breaks a caller fails until it raises the number, so the
  break and what it costs are reviewed together, and not found when a
  release is made.
- **Against the last release, never against a release with a label.**
  The number is a promise to whoever has the last release; those with a
  label promise nothing to one another. A method added in one and taken
  out in the next breaks nobody who has the release, and a comparison of
  the two would say it did.
- **It gives the least, not the most.** It sees what a package's
  assemblies offer. A behaviour that changed, a command's arguments, the
  format of a file, what a tool writes: none of these is seen, and each
  is raised for by judgement. A package that is a program and no library
  is not compared at all.
- **The number is never lowered.** A break that is undone leaves the
  number where the break put it. Too high promises less than is kept; too
  low breaks a caller.
- **No baseline, no check.** A repository before its first release has
  none, and its first release is whatever the file says.
- **The baseline is set in the change that follows a release**, with the
  number. The same change takes out what a package said while the
  baseline did not have it yet.

## A release with a label

A repository that is not ready to promise releases its number with a
label: `1.2.0-preview.3`. Such a release is published like any other and
kept for good, and says by its label that the next may differ in any way.

- **The file says which a release is.** It holds the label beside the
  number, or none. With one, a release is made with it; with none,
  without. The build refuses the other, so neither is made for the other
  by mistake, and going from one to the other is a reviewed change.
- **The label is `preview`, or `rc`** for a release nothing more is meant
  to change in. They are the same to the build and to the check, which
  compares both with the baseline. Start with `preview`; `rc` is for the
  release that first needs a time of standing still.
- **The counter is the release's own**, given with what starts it, and
  stands after a dot as `ci`'s does.
- **They sort where they belong:** `preview` after `ci` and `dev`, so
  what was published is preferred to what was not; `rc` after `preview`;
  and the release itself after all of them.
- **Before a library's first release without a label, what it shows its
  callers is reviewed whole**, in a change of its own: each public type
  and member is kept for a caller that can be named, and the rest taken
  back. That release is the first whose surface is promised. A program
  nothing references has none to review.

## An older line is patched on a branch of its own

A release that needs a fix after the default branch has moved on is fixed
on a branch for its line, `release/1.2`, made from the release. The
branch has its own number, the line's next patch, its own baseline, the
line's last release, and no label. The check there refuses a break and an
addition alike, which is what a patch is. Several lines are several
branches, and each is released from its own.

## The build says what kind it is

What follows the number is written nowhere. The build is told its kind and,
for `ci`, the pipeline's counter, and derives the rest:

| Kind | Version | Built by | Goes |
|---|---|---|---|
| `dev`, the default | `1.2.0-dev` | a developer's machine, and the pipeline of a change request | nowhere |
| `ci` | `1.2.0-ci.42` | the pipeline of the default branch, numbered by the pipeline's own counter | to the host's registry |
| `preview` | `1.2.0-preview.3` | the pipeline a release starts, where the file has a label | to the public registry |
| `release` | `1.2.0` | the pipeline a release starts, where the file has none, and nothing else | to the public registry |

- **`dev` is the kind that is safe.** Whatever a dev build does, it reaches
  no registry and nobody else's machine. A machine and a change request's
  pipeline are one kind for that reason, and need no telling apart: the
  commit hash in the informational version says which code it was.

- A package with no label was built as a release. No other build can produce
  one, so a version cannot claim to be what it is not.
- The counter stands after a dot, where it is compared as a number: `ci.9`
  comes before `ci.10`, and `ci9` would come after `ci10`.
- `dev` sorts after `ci`, so a package packed on a machine is preferred there
  to the pipeline's of the same number.

How a toolchain's build is told its kind, and what its registry asks of a
version besides, is in the toolchain's file.

## Two registries, one kind each

| Registry | Takes | Kept |
|---|---|---|
| the host's own, beside the repository | `ci` builds | the newest few; the pipeline removes the rest |
| the toolchain's public registry | releases, with a label or without | for good |

A `ci` or `dev` package never goes to the public registry: a version there
cannot be removed, and whoever finds it should be able to take it for finished. A
`dev` package goes to neither. A release is not written yet in this
toolkit; until it is, a repository publishes `ci` builds only.

**A `ci` package is meant to stay private**, in a repository that is
public too: it is what a pipeline leaves on its way, and whoever found it
beside the code would take it for what the repository publishes. A
repository that wants its `ci` packages seen says so. The host file has
how a package's visibility is decided there, how it is checked, and what
is the user's to do where a new package does not start private.

## A pipeline for each kind

A pipeline is named for the kind of build it makes, and the kind says how
far its work can reach:

| Pipeline | Started by | Does | Reaches |
|---|---|---|---|
| `dev` | a change request | builds and tests | nothing |
| `ci` | a push to the default branch | builds, tests, packs, deploys | the host's registry |
| `release` | a release | builds, tests, packs, deploys | the public registry |

- **`release` makes the kind the file says**, `preview` or `release`, and
  refuses a release whose name disagrees with the file in its number or
  its label.
- **They share their steps.** Restore from the lock files, build, run the
  unit tests and, for the two that publish, pack: written once, and each
  pipeline calls it with its kind. Integration tests need a live dependency
  and are not run here.
- **`dev` has no deploy at all**, not one that is passed over. A change
  request shows the one thing that happens to it. Where the file names a
  baseline it packs all the same, since packing is what checks the
  number, and what it packed goes nowhere.
- **`ci` and `release` deploy exactly the packages their own run tested.** A
  repository that packs nothing has no deploy. `ci` builds again what `dev`
  built: the merged commit is not the one the change request tested.
- **A repository takes what it has a use for.** `dev` alone suits one that
  publishes nothing. `release` is not written yet in this toolkit.

**A pipeline runs for what it builds.** It names the folders and files its
build reads, and a change that touches none of them starts no run. The two
lists differ, each by what its pipeline is for:

- **`dev`'s is everything a build reads**: all the code, the tests, the
  build files every project inherits, what is packed.
- **`ci`'s is what a package is built from**: the code that is published
  and the build files it inherits. A change to a tool, a sample or a test
  alone was built and tested as a change request, and gives no package
  that differs from the last, so it starts no `ci` run and publishes
  nothing.

**What that leaves unbuilt.** A change to tests alone is never built on the
default branch as merged. Two such changes that each pass as a change
request and fail together are found by the next change to the code, whose
`ci` run then fails and deploys nothing until the tests are mended. That
is taken for the price of not publishing a package that is the last one
again; a repository that will not pay it puts its tests on `ci`'s list.

A list is its pipeline's own account of its sources, and a repository
drifts from it in silence: a build file left off it is a change nothing
builds. A scrub compares each with the tree, [`../scrub.md`](../scrub.md),
*A pipeline's trigger list is still true*.

A pipeline is given no stored secret where the host can do without one, and
the host file says how.

**What is too slow for these, or asked only now and then, is a check on
demand**: a run of benchmarks, a test suite of a standard, the unit tests
on another machine. It is a pipeline of its own that no change starts,
named for its kind: [`checks-on-demand.md`](checks-on-demand.md).

## What is not a package goes to the host's releases

A program that stands alone, an archive of programs, a file a user
downloads and runs: none is a package, and none goes to a registry. Each
is attached to the release on the repository's host, which is where such
files are looked for. The `release` pipeline is not written yet in this
toolkit; this is what it is to do, and what a repository plans for until
then.

- **By the pipeline that releases the packages, from the same commit and
  under the same version.** A file attached by hand, or built on a
  machine, is a file nobody can make again.
- **One for each system and processor it is built for**, named for the
  program and the target, never for the build.
- **It carries what a package carries:** the terms, the notice, and a
  page that says what it is. Programs gathered into an archive have the
  three inside it. A program attached as one file has them attached
  beside it, once for the release.
- **No package is made only to carry a program.** A tool's package gives
  the commands its toolchain lets one package give, and the toolchain's
  file says how many. A further program, a helper beside the main
  command, is attached to the release; so is the command itself built to
  run with nothing installed, under the command's own name. A second
  package for either is a second thing to publish and keep in step.

## A package of what is not the repository's own

A translation or a port of another's code, another's data, files generated
from another's sources: where their terms are not a permissive licence with
an identifier, or are not clear, a package of it is not released as the rest is.
[`../derived-work.md`](../derived-work.md) has what is settled first, how
the files are marked, and what such a package says of itself.

## A committed reference names a release

A project refers to a package this organization builds by a released
version, with a label or without, never a `-ci.` or `-dev` one: a build
that depends on a version the registry has since removed cannot be
repeated, and the public registry removes none. To try a change against a
`ci` or `dev` build, the version is overridden from a file git ignores or
from the environment, never by editing a tracked file — an edit meant to be
temporary is committed sooner or later, and it rewrites the lock files with
it.

**One exception, with an end.** Until a package has its first release there
is no released version to name, and a repository that needs it commits a
`-ci.` reference. Such a repository says so in its `TODO.md`, with the first
release as what closes the entry, and builds only where the registry can be
read. What it commits still names public sources alone: the registry is
reached through files git ignores, which the host file describes under
*Reading a package*.

The exception is taken in two places, and each is temporary and has a
`TODO.md` entry of its own, closed by the same first release:

| Where | What is relaxed | Offered |
|---|---|---|
| a developer's machine | the committed reference is a `-ci.` version, restored from the host's registry | when the reference is added; at initialization only where the user names such a package there, never as a question of its own |
| the repository's pipeline | its restore reads the host's registry as well | only once the repository is on its host |

**The second cannot be offered at initialization, and the order is
fixed.** A pipeline reads another repository's package only after that
package has been told to let it, and a package can only be told about a
repository that exists on the host. So: the repository is pushed; the user
gives it read access on each package it needs, which is theirs to do and
no agent's; and only then is the pipeline added, as its own change
request. A pipeline added before the access is given fails at restore, and
reads as a broken pipeline and not as a missing permission. The host file
has the steps, under *Another repository's pipeline*.

## Adopting it

Offered when the repository is initialized, unless it lists no toolchain
and so has nothing to build, and again whenever a pipeline,
a package or a version is asked for in a repository whose `.agentics.yaml`
still says `delivery.versioning: false`. The `ci` pipeline packs and
publishes and so needs versioning: asking for it is asking for both.
Versioning alone is a complete answer, and so is the `dev` pipeline alone,
which needs none.

**Confirm first, in one message**, what is not already said:

- how far to go: versioning alone, the `dev` pipeline alone, or versioning
  with both pipelines;
- the number to start from, `0.1.0` unless the user has another;
- the name packages are published under;
- with a pipeline: the name of the environment variable a developer's
  machine keeps its package-reading token in. Offer the host file's default
  and use what the user confirms; a machine may already have one under
  another name.

Then, each step leaving the repository building:

1. Give the repository its version and its packaging, by the toolchain's
   file: the number set, the build able to make each kind, and each kind
   checked.
2. Add the pipelines, by the host file, as a change request of their own.
   They are never part of a repository's first push, which would deploy
   before anyone had looked: a repository that is being initialized takes
   this step once it is on its host, and stands until then as one that is
   versioned and has no pipeline.
3. Say in `DESIGN.md` that the repository is versioned and where its packages
   go, and add the files step 1 put at the root to the list of root build
   files in `AGENTS.md`.
4. Record it in `.agentics.yaml`, under `delivery:` — `versioning: true`,
   the `pipeline`, and the variable's name as confirmed — and remove the
   entry initialization left in `TODO.md`. Remind the user of what is theirs
   to do and no agent can: the host file lists it.

Step 1, with 3 and 4, stands without the pipeline: a repository can be
versioned and have none. The `TODO.md` entry then stays, reworded to the
pipeline alone.

**The `dev` pipeline alone** is step 2 and step 4 and nothing else: the
change request of step 2 adds `build.yml` and `dev.yml` and leaves `ci.yml`
where it is, and step 4 records the `pipeline` with `versioning: false`.
The `TODO.md` entry stays, reworded to the version and the pipeline that
publishes. A repository that later publishes takes the other steps then,
and adds `ci.yml` beside the two it has.

**The copies are the repository's.** A sync replaces the templates and not
the files copied from them, and its report lists the templates of copied
files that changed since the recorded commit. Where one is listed, compare
it with the copy and take what applies, before the sync is committed.

## Toolchains

| Toolchain | File |
|---|---|
| `dotnet` | [`dotnet.md`](dotnet.md) — `Version.props` and `Packaging.props`, the build's two properties, what NuGet asks of a version, and the first step of adopting |

Only .NET today. Another toolchain gets a sibling file and a row; what it
cannot do as this file says — a version that is a tag and not a file, a
toolchain with no registry — is said there, and this file is then reworded
to what both hold to.

## Hosts

| Host | File |
|---|---|
| GitHub | [`github.md`](github.md) |

Only GitHub today. For another host, add a sibling file here with the same
sections, and a row above; do not generalise this file around it.
