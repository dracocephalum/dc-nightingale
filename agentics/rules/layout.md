# Repository layout

Two modes. Ask which one; do not infer it from the path name. A repository
that lists no toolchain is asked neither: *A repository of documents* below.

The unit of organization is the **component**: what builds and versions
together, in a folder of its own. What that is on disk is its toolchain's —
for .NET one solution with its `src/` and `test/` pair — and *A toolchain's
own layout* below names the file for each. A component may hold as many
projects as it needs, and may produce **more than one deliverable** — an
internal and an external API built from the same component, each with its
own pipeline and its own release cadence.

What makes it one component is that its parts **build and version together**,
not that they deploy together. The component's boundary is a build decision;
when each artifact ships is a pipeline decision, and the two are allowed to
differ.

**Components reference each other as packages, never by path.** A reference
from one component's folder into another's builds, and that is the problem:
it quietly makes the two components one — a change to either rebuilds both,
and neither can be released without the other — while the folders still claim
they are separate. So a component consumes another as a package, at a
version, from where packages are published.

Until there is such a place, a reference by path is allowed as a **recorded**
workaround, and the record is what keeps it temporary: the comment the
toolchain's file gives, above each one, verbatim, and one entry under
*Decisions pending* in `TODO.md` naming the switch to packages as what closes
it.

**A component that is never released may reference another by path.**
The rule above protects a release: two components that are each released,
as a package or as a deployment, must each be releasable alone. A component
under `tools/` or `examples/` has no release, and is of little use except
against the others as they are in the tree: a benchmark that measured the
last published package would say nothing of the change being made. So such
a component may reference any other by path, with no comment and no
`TODO.md` entry, because it is not a workaround. Three things keep it from
spreading:

- **One direction only.** A released component, whatever its category,
  never references one under `tools/` or `examples/`, and still reaches
  another released one only as a package. Between two that are never
  released there is no release to protect, and either may reference the
  other.
- **It is allowed, not required.** A tool the build itself runs may prefer
  the last released package, so that a broken tree cannot break the tool
  that builds it; a sample may prefer it to show what a consumer gets.
- **Nothing of it is packed.** The referencing component is marked as never
  packed, as its category already asks; the toolchain's file has the
  spelling.

It is not a pipeline's job to police any of this. A pipeline builds its
component as though the references were packages; where a reference by path
stands, by the workaround or by the paragraph above, the trigger has to
include the referenced components' paths, and that is the whole of the
pipeline's involvement.

Split into two components when the code genuinely diverges — separate
dependencies, separate lifecycles, a change to one that cannot break the
other — not merely because there are two things to deploy.

| Mode | Components | Shape |
|---|---|---|
| **standalone** | exactly one | the component *is* the repository |
| **monorepo** | many | each lives under a category folder at the root |

So standalone is not "a small repo" — it is a **single-component** repo. Several
projects built from one solution are still standalone, and so are several
deliverables produced from it.

## Naming rules

These apply in both modes and are the source of most inconsistency if left
implicit:

| Thing | Convention | Example |
|---|---|---|
| Directories | lowercase, hyphenated | `proxy-gateway` |
| Component folder | the main deliverable's **last** name segment, kebab-cased | `Contoso.ProxyGateway.Core` → `core/` |

What a toolchain names besides — a solution, a project, a namespace, a test
project — is in its file, with the case it writes them in.

**The folder takes the last segment only**, because the repository already
carries the rest: `Contoso.Ordering.Core` in a repository called
`contoso-ordering` lives in `core/`, not `ordering-core/`, which would repeat
what every path under the repository already says. Use more segments only
when two components would otherwise collide — `Contoso.Ordering.Api` and
`Contoso.Billing.Api` in one repository become `ordering-api/` and
`billing-api/`. Never the repository's own directory name: that names the
repository, not a component, and the two stop being interchangeable the
moment a second component exists.

## Standalone

The component is the repository. Its code is at the root, beside the root
documents, `agentics/` and, once there is something to put in it, `docs/`:

    <repo-root>/
      AGENTS.md
      README.md                      the component README - what it is, how to run it
      agentics/                      the toolkit's: rules/ this repository is held to, and templates/; replaced whole by a sync
      docs/
        rules/                     the repository's own rules and their index, AGENTS.md - once it has any
      ...                            the component, as its toolchain lays it out

The whole tree, with the build files a toolchain puts at the root, is in the
toolchain's file.

## Monorepo

Root-level folders, created **only as needed** — an empty directory tree is
noise, and a folder that exists implies a decision that has not been made:

| Folder | Contents |
|---|---|
| `services/` | deployable services |
| `libraries/` | packages published for others to consume |
| `jobs/` | scheduled executables (Kubernetes CronJobs and similar) |
| `tools/` | never shipped to production: what builds, tests or measures the rest, a benchmark project among them |
| `examples/` | runnable samples of the repository's own libraries, a component per subject holding its scenarios; never shipped — see *Samples* below |
| `infrastructure/` | Terraform and similar provisioning |
| `ui/` | front-end applications that are **deployed** — a shared component library is a package and belongs in `libraries/` |
| `docs/` | documentation written for people — architecture, decisions, guides — and `rules/`, the repository's own rules with their index |
| `agentics/` | what agents follow: `rules/` and `templates/`; the toolkit's, shipped with every repository and replaced whole by a sync |
| `build/` | CI/CD pipeline definitions |

Each component gets a kebab-case folder under its category, and **inside it
the standalone layout of its toolchain repeats**:

    <repo-root>/
      README.md                      map of categories
      services/
        README.md                    map of components in this category - one row each
        proxy-gateway/
          README.md                  what it is, how to run it, configuration
          ...                        the component, as its toolchain lays it out
      libraries/
        README.md
        message-contracts/
          README.md
          ...

### Nothing builds the repository as one

Each component is built by itself. No file at the root lists every component
for a build, whatever a toolchain calls such a file: it grows with every
component added, it makes an unrelated change rebuild the tree, and it is the
one file every component's author has to touch. A pipeline builds only the
components a change touches, which is the point of the layout.

What a toolchain shares between its components — the configuration every one
of them inherits — exists once, at the repository root, and is never copied
into a component's folder. For .NET both are in
[`layout/dotnet.md`](layout/dotnet.md): *One solution per component, none at
the repository root* and *Config lives at the root only*.

## A repository of documents

Applies where `repository.toolchains` in `.agentics.yaml` is empty: the
repository holds documents — notes, guides, rules — and builds nothing.

- **It has no component**, and so no `src/`, no `test/`, no solution and no
  category folders. `layout` reads `standalone`, the mode without
  categories, and `namespace` is empty; neither was asked.
- **Its documents are under `docs/`**, in a folder for each subject once one
  folder no longer shows what is there. A folder's `README.md` is the map of
  what it holds. Rules written for agents are under `docs/rules/` with their
  index, as in any repository: *The toolkit's rules and the repository's*
  below.
- **Folders and files are lowercase and hyphenated**,
  `docs/onboarding/first-week.md`. The root documents, a folder's `README.md`
  and an index `AGENTS.md` keep their upper-case names: *Root documents*
  below.
- **A document that a host or a tool reads at a path of its own stays at
  that path**, whatever the two bullets above say.
- **The day it is to build something, it adopts a toolchain**: *Adopting a
  toolchain* below, which has what is done *from a repository of
  documents*. The layout mode and the namespace prefix are asked then, and
  `AGENTS.md` and `README.md` are brought to what a repository that builds
  has.

## The toolkit's rules and the repository's

Two folders are the toolkit's, and a sync replaces them whole: `agentics/` —
the rules under `rules/` and the templates — and the toolkit's shims under
`.claude/skills/`, a shim of the same name included. Nothing in either is
edited in place. A change to a rule that should hold everywhere is a pull
request to the toolkit; one that holds only here is a rule of the repository's
own.

The repository's own rules live in the folders `rules.local` in
`.agentics.yaml` names — `docs/rules/` by default — each with an `AGENTS.md`
index: the same two-column table as the root's, links relative to the
repository root, pointing at anything — a rule beside it, `DESIGN.md`, a
folder's README. Neither the folder nor the index exists until the first rule
does; that day, the index starts as a copy of
`agentics/templates/rules-AGENTS.md`. The sync copies its rows into the
generated block of the root `AGENTS.md`, after the toolkit's, so adding a rule
is a file and a row in the index and never an edit of the root. A shim of the
repository's own keeps a name no toolkit shim has.

A row with no rule behind it is not a rule and does not open the folder: one
that only sends the reader to a document of the repository's own —
`VARIANCES.md`, `PLANNED.md`, `IDEAS.md`, `ROADMAP.md`, a folder's README —
goes in the root `AGENTS.md`
outside the block, a second table in the same columns right after it, which no
sync touches. The index is for rules; its links resolve only once its rows are
in the block, so an index that holds nothing else is a broken file wherever it
is read in place.

Opting out of a toolkit rule is declared: its path under `agentics/rules/` in
`rules.excluded`. The sync removes the file and its row; a link to it from
another toolkit document then fails the link check, which is the honest
statement that this repository does not hold that rule. Deleting the file
instead is undone by the next sync.

The root `AGENTS.md` is the repository's, except the block between
`<!-- agentics:guidelines -->` and `<!-- /agentics:guidelines -->`, which the
sync regenerates from the toolkit's template and the local indexes. Anything
outside the block — a section, a second table, a sentence — is never touched.

### Precedence

A local rule and a toolkit rule that disagree have no referee: an agent reads
whichever row its request matched, and reconciling two documents it was not
told are in conflict is a hope, not a mechanism. So precedence is declared,
never implied:

- **To replace a toolkit rule, exclude it and write the replacement.** Then
  one rule exists, and the question does not arise. This is the only override
  with a guarantee.
- **To narrow or extend one, the local document names the toolkit rule it
  amends in its first lines** — "applies on top of `agentics/rules/x.md`;
  where they differ, this one holds" — and its row keeps a trigger of its own,
  so the agent arrives at the amendment from the index rather than at the
  original. A local row whose trigger a toolkit row already has is a competing
  row, and the sync reports it. Local rows sit after the toolkit's in the
  table; that order is not precedence, and nothing reads it as such.
- **No fine-tuning is guaranteed to hold** against a toolkit rule that still
  exists, and the toolkit cannot test the combination: the rules are verified
  as shipped. A repository that amends one owns the result.

A repository that belongs to an organization has a third source, the
organization's rules, which it reads at their address and does not hold.
What they may decide, and what a repository that departs from them does, is
[`organization/organization.md`](organization/organization.md), *Which rule
holds*.

## Root documents

Four documents live at the repository root, each answering one question, so
nothing is said twice:

| Document | Question | When |
|---|---|---|
| `README.md` | what is this and how do I run it | always |
| `AGENTS.md` | which rule applies to what I am about to do | always |
| `TODO.md` | what is owed, blocked or undecided | always |
| `DESIGN.md` | why is the code shaped the way it is | the day a reader could not infer it |

`DESIGN.md` is written once the first non-obvious seam exists — a wrapper that
defeats a framework default, a schema patched rather than replaced, a
lifecycle the code enforces at startup — and kept short: the seams and the
reasons, not a restatement of the type comments, which already say what;
which fact goes in which of these documents, and which stays in the code, is
[`coding/where-facts-live.md`](coding/where-facts-live.md). It
is the page an agent reads before changing anything, so `AGENTS.md` points at
it. A repository that mirrors a reference product may add `VARIANCES.md` for
the deliberate differences. What is planned, and what is only an idea, have
documents of their own, below. The rows of all three go in `AGENTS.md`
outside the generated block, not in a local rules index — *The toolkit's
rules and the repository's* above.

### What is planned, and what is only an idea

Two more documents are optional, and take out of `TODO.md` what is not owed
now. With it they are three steps of how far a thing is decided:

| Document | An entry is there because | It leaves when |
|---|---|---|
| `IDEAS.md` | someone thought of it, and it may never be wanted | it is taken up into `PLANNED.md` or `TODO.md`, or dropped |
| `PLANNED.md` | it belongs to the product and nobody is working on it: it waits its turn, or is deferred until something calls for it | work starts and it is in `TODO.md`, or it is built and `DESIGN.md` has it |
| `TODO.md` | it is owed, blocked or undecided now | it is done |

- **`PLANNED.md` promises that a thing is on the radar, and no more**: not
  that it will be built, and not when. An entry says what it waits for, a
  turn, a need, a first user, and the approach where one is decided.
- **`IDEAS.md` promises nothing.** An entry may turn out not to be worth
  doing, and is allowed to be vague and to be wrong; writing it down saves
  thinking of it again. It says what would settle it, where that is known.
- **The test between the two is whether anyone has decided that the thing
  belongs to the product.** Where nobody has, it is an idea, however well
  it is worked out.
- **A repository with neither keeps to `TODO.md`**, and adds one the day
  `TODO.md` holds what nobody means to do soon. Initialization writes
  neither.
- **An entry moves, and is not copied.** What is taken up leaves the
  document it was in, in the change that takes it up.
- **`PLANNED.md` was `PENDING.md`**, and a plan in parts was under
  `docs/pending/`. A repository that has the old names renames the file,
  the folder and every link to either in one change. Until it has, the
  quick scrub says that the plans have the old name and are not read
  ([`scrub.md`](scrub.md), *`TODO.md` is still true*).

### A roadmap, where the plan has outgrown its file

`ROADMAP.md` is optional, and most repositories never need one. It is
added when the horizon is long and `PLANNED.md` no longer shows it: the
order of the work is spread over several sections, finished steps are
still listed among the open ones, and nobody can say from the file what
comes next or what waits for what. Until then the order is a list in
`PLANNED.md` or `TODO.md`, and a roadmap would only say it twice.

Where a repository has one:

- **It holds the order, and the other documents the detail.** Stages in
  the order they are to be reached, each a paragraph: what it is for, what
  it needs first, roughly what it takes, and the sections of `PLANNED.md`
  or `TODO.md` that hold its parts. An ordered list of steps that lived in
  one of those moves here, and the file it left points here.
- **It may hold what nothing else does.** A stage far off, a direction, an
  idea worth keeping in view, needs no section in `PLANNED.md`, no entry
  in `TODO.md` and no plan behind it. It is a paragraph here until it
  comes near, and is worked out then. The roadmap is the least exact of
  the root documents on purpose. An idea that is of no stage is in
  `IDEAS.md`, where the repository has one.
- **A stage is named for what it ends with, and not numbered** in its
  heading: a reference to it from another document is its name, and a
  number in the heading is a name that changes when a stage is put in
  front of it. The order is the order of the headings.
- **What follows no stage has a place of its own**, after the stages:
  work that can be taken whenever it is wanted, each item saying what it
  needs.
- **Done is a line.** A stage whose parts are built, with their reasoning
  in `DESIGN.md`, is cut down to a line under a first heading that says
  what is behind.
- **It is changed first.** When the order changes, the roadmap changes in
  that change and the other documents follow; a roadmap that trails the
  work is worse than none.

Its row goes in `AGENTS.md` beside the others of the repository's own:
read it when asked what comes next, in what order, or what a piece of
work waits for.

### A root document that has outgrown one read

Optional, and most repositories never need it: a `DESIGN.md` is meant to
stay short. Some do not, a product that implements a large specification
above all.

**It is done for what a document costs to read.** A document is read
whole or not at all: an agent that needs one decision of a `DESIGN.md`
of 300 KB pays for all of it, some 75,000 tokens, every time, and a tool
that fetches a page may cut it short before the decision. Parted by
area, the same question costs the page at the root and one part, a
tenth of that. [`optimize.md`](optimize.md) has the arithmetic and how
to measure; a document past about 80 KB is where it starts to pay.

**What the toolkit gives is where things go**, and each of these stands
by itself. A repository that exists takes them one at a time, in this
order, and may stop after any.

- **The document is parted by area**, into `docs/<document>/<area>.md`,
  as `docs/design/memory.md`. An area is what is read together and
  changes together, most often a part of the code, and not a version of
  a specification or a date: the cut is right where a question is
  answered by one part. A part is kept under the size above, and one
  that nears it is parted again by what it is about.
- **The page at the root stays**, under its name, for a person who comes
  to it and as the one page an agent reads first: how the whole works in
  a few lines that seldom change, and a table of the parts with what
  each holds, so that the part to read is chosen without opening any.
- **Two documents parted alike use the same names.** Where the design
  and the plan are both in parts, `docs/planned/memory.md` holds what is
  planned of what `docs/design/memory.md` has built, and a plan that is
  built moves from the one to the other in the change that builds it.
- **A decision is a heading that states it**, a sentence and not a
  title, so that it has an address and a reader can go to it without
  reading what stands around it. What follows says why, what was
  measured and what was not taken. The lint is told that a heading may
  be as long as a sentence, `heading_line_length` under `MD013`, and the
  heading ends without a full stop, which `MD026` reports.
- **A citation is a link to the heading**, never the document's name
  and a quoted title. In prose the link is by reference, `[*Title*][]`
  with where it leads at the end of the file, so that lines stay under
  their length; in a table it is in line.

**Moving the text is done by a script, and shown to have changed
nothing.** The parts are cut by a list of which passage goes where,
which is what is reviewed; the script holds the words of every passage
before against after, and a change of wording is a commit of its own.
A move reviewed by reading thousands of moved lines is not reviewed.

**What a repository may build on this is its own**, written in its own
toolchain and kept by it; the toolkit ships none of it. One repository
that uses the toolkit has each of these, and they are given as what was
found worth having there, not as rules:

- **A test that follows every link** of the documents to its file and
  to its heading, as the host makes an anchor of one, and holds each
  part to its size. The scrub's check of links, in
  [`scrub.md`](scrub.md), is run by hand and stops at the file, for a
  link by reference as for one in line.
- **A pipeline of the documents, apart from the one that builds.** A
  workflow of its own lints the Markdown and runs the tests that read
  documents and no other, building only what those need. It starts for
  every Markdown file, the toolkit's rules among them, and for whatever
  else a link leads to: the settings file, the licence, a picture. The
  pipeline that builds then lists what a build reads and no document,
  as its own comment has it, and a change to the code still runs those
  tests there with the rest. Named in the list of the pipeline that
  builds instead, the documents were found to leave a gap: a link leads
  to files that list does not name, a rule of the toolkit say, and a
  sync that renamed one started nothing and broke the test for whoever
  came next.
- **A list of the documents for a reader that fetches files**,
  `llms.txt` at the root: each by the address that gives it as text,
  with what it holds. A host may let such a reader fetch a file and not
  list a folder, so a file is found from a list or not at all.
- **A document that is a table written from the code**, where a product
  has something to count: a row is a few lines that head the thing it
  is about, a test writes the table from those lines and fails where
  the table differs, and nobody edits the table.

## Creating a component

The procedure is the toolchain's: the templates, what they emit that the
build refuses, the wiring of tests, the verification. For .NET it is
[`coding/csharp/csharp-new-project.md`](coding/csharp/csharp-new-project.md),
which also backs `/new`. The first component created at initialization
follows it too.

### Samples

A sample under `examples/` is a component like any other, with its own
solution, `src/` and `test/`, and it exists to show a consumer how the
libraries are used against something real. Its shape keeps it from drifting
away from what is verified, and keeps it cheap to build:

- **One component per subject, not per scenario.** Every scenario of one
  thing a consumer would pick, one backend or one library, lives in one
  program: `examples/<subject>`. A component per scenario builds the same
  dependencies once per scenario. Measured on eight of them: about six
  minutes to build and test them all, against two and a half as one.
- **A scenario is a folder in the source project.** Its code and a
  `README.md` that walks through it, nothing else. The component's README
  lists the scenarios and links each.
- **One scenario method does the work and returns a report.** A static
  `Scenario.RunAsync` takes what it needs and a `TextWriter`, narrates each
  step to the writer, and returns a record of what it observed.
- **One entry point names the scenario.** Without an argument the program
  lists its scenarios; with names it runs those; with `all` it runs every
  one and goes on after a failure. One file holds the list: name, a line of
  what the scenario shows, how to run it. The exit code says whether every
  scenario asked for completed.
- **The program prints; the test asserts.** The test project has a test per
  scenario that runs the *same method* with a null writer and asserts the
  report. A scenario whose test exercised different code would be a scenario
  nobody has run.
- **What scenarios share is a folder of the same project.** The hosting, the
  throwaway resources and the program around the scenarios go in `Common`,
  so each scenario is only its steps.
- **A scenario owns what it creates and leaves nothing behind.** Each makes
  its own database, file or container, never one another scenario uses, and
  removes it, pass or fail. Their tests run one at a time when what they
  create is heavy.

A sample that needs a real dependency is an integration test and is gated
like one; see `csharp-unit-tests-rules.md`.

## Choices made here

Recorded so they are not re-litigated per repository:

**`agentics/` for the rules, `docs/` for people.** The rules and templates
agents follow live in `agentics/`, named for their audience, and ship with
every repository. `docs/` is kept for documentation written for people —
architecture, decisions, guides — and exists only when there is some. Mixing
the two in one folder is what happened first: the rules were under `docs/`,
on the grounds that `docs/` is what GitHub Pages expects — which is a reason
about human documentation, and the wrong one for a folder of agent rules.
When `docs/` does exist, it is `docs/`, not `doc/`: what GitHub Pages expects
and what the .NET repositories use.

**`ui/`, not `apps/`.** The categories are cut by *kind of deliverable*, and
`ui/` names that axis for a front-end the way `jobs/` does for a scheduled
executable. `apps/` would overlap: a web API in `services/` is also an app.

This does cut against the dominant monorepo convention, which is worth knowing
rather than discovering. Nx uses `apps/` and `libs/`; Turborepo uses `apps/`
and `packages/`, and in its own starter `packages/ui` is a **shared component
library** consumed by the apps, not an application. Anyone arriving from that
world will read `ui/` as the design system. The row above says which it is —
deployed front-ends here, component libraries in `libraries/` — because the
name alone cannot carry that.

`test/` and `.slnx` are choices of the .NET layout, and are with it.

## A toolchain's own layout

What a component is on disk, what is named besides the folders, and how its
tests are set up belong to the toolchain that builds it:

| Toolchain | File | Holds |
|---|---|---|
| `dotnet` | [`layout/dotnet.md`](layout/dotnet.md) | references between components as .NET spells them; the names of solutions, projects, namespaces and test projects, with the `.Core` exception; both trees with their build files; one solution per component; configuration at the root only; test projects, the test stack and keeping it current |

A section that was once in this document and is one toolchain's is in that
file under the heading it had.

**What a toolchain owns is listed.** `agentics/templates/<toolchain>/manifest`
names its rules and its templates, and `root/` beside it holds the files it
puts at the repository root, each at the path it has there. Every
toolchain's files are under `agentics/`, listed in `repository.toolchains`
or not; only a listed one has its files at the root and its rows in
`AGENTS.md`.

### Adopting a toolchain

Applies when a repository starts to build with a toolchain it does not
list: a first Go module in a repository of .NET components, say. It needs
no toolkit at hand, since the files are already under `agentics/`, and it is
a change of its own, from a clean tree.

1. **The toolchain has a folder**, `agentics/templates/<toolchain>/`, with a
   `manifest`. Where it has none, the toolkit this repository was last
   synced to did not have the toolchain: sync first, as a change of its own,
   and where the toolkit still has none, say that the toolchain is not
   supported and stop.
2. **Its root files**, never over one that is there:

       (cd agentics/templates/<toolchain>/root && find . -type f) | sed 's|^\./||' \
         | while read -r f; do [ -e "$f" ] && echo "exists: $f" || echo "to copy: $f"; done

   Copy each that is to copy, to the same path under the root. One that
   exists is the repository's: compare the two, take across what the
   toolchain needs, and say what was done.
3. **The list**: add the toolchain to `repository.toolchains` in
   `.agentics.yaml`.
4. **Its rows in `AGENTS.md`**: the rows of the block in
   `agentics/templates/root-AGENTS.md` that link into a path the manifest
   names, added to the block of `AGENTS.md` where the template has them. A
   later sync writes the same rows.
5. **Its parts in `AGENTS.md`**, outside the block. The template has a line
   `toolchain: <name>` wherever a toolchain's text belongs, and the
   toolchain's own `root-AGENTS.md` has the part of each name:

       awk -v name=<name> '{ sub(/\r$/, "") }
         /^<!-- ==== part: / { on = ($0 == "<!-- ==== part: " name " ==== -->"); next }
         on' agentics/templates/<toolchain>/root-AGENTS.md

   Put each part where the template's line stands between the text
   `AGENTS.md` already has, after the part of a toolchain that is there, and
   fill its placeholders.
6. **The first component**, by the toolchain's procedure, *Creating a
   component* above.
7. **Verify**: the toolchain's build and tests, and a scrub, whose checks 6
   and 13 compare the list with the code and with the root.

**From a repository of documents**, whose list was empty
(*A repository of documents* above), four things more, after step 3 and
before step 4. They are what its initialization left out because nothing
was built:

- **The layout mode and the namespace prefix are asked**, as an
  initialization asks them, and written to `repository.layout` and
  `repository.namespace`. Neither is taken from what was recorded:
  `standalone` and an empty prefix were set there, not chosen.
- **`AGENTS.md` gets back what it was written without.** The sections *Code
  intelligence* and *Building and testing* are taken from
  `agentics/templates/root-AGENTS.md` and put at its end, in that order;
  step 5 then fills them. Where the mode is `monorepo`, the layout variant
  is swapped as well: the monorepo variant of the template in place of the
  standalone table, its folder rows trimmed to the categories that exist,
  and the row for `docs/` kept.
- **`README.md` takes the variant of the mode** from
  `agentics/templates/root-README.md`, in place of the `DOCUMENTS` one. What
  that variant said of the documents is kept, as a section of the new one:
  they are still there.
- **The Serena project file** that the section brought back names,
  `.serena/project.yml`, is written with the toolchain's language named,
  for .NET `serena project create --language csharp`. Where `serena` is not
  installed, the command goes in `TODO.md` and the adoption goes on.

The documents stay where they are. This is not the conversion of a
standalone repository to a monorepo: there is no component to move, so
whichever mode is chosen is written directly.

Dropping a toolchain is the same in reverse and is never done in passing:
its code first, then its root files, its rows, its parts and its place on
the list, each named to the user before it goes.
