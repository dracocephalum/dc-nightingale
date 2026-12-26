# Scrub — recurring consistency and drift checks

Applies when asked to scrub, sweep, audit, or check this repository for
consistency or drift; and as a matter of routine after a move or rename, before
a release, and whenever the toolchain has moved underneath the repository.
It has three depths, *Three depths* below: one that runs as a step of
something else, with nobody asking for it, is the quick one.

**This finds inconsistency, not bugs and not rule violations.** The bug pass is
the built-in `/code-review`; the rules pass is
[`coding/code-review.md`](coding/code-review.md). What the documents cost to
read, and making them smaller, is [`optimize.md`](optimize.md): a scrub
borrows its way of measuring to size a deep one, and changes nothing by it.
Building and testing are in `AGENTS.md` under *Building and testing*, where
the repository has a toolchain, and are not repeated here: the quick scrub
is cheap enough to run without thinking about it.

## Report, do not fix

Produce a findings table and change nothing. Some findings are genuinely the
user's call — a baseline drift is a decision about whether to re-baseline, not
a file to rewrite — and a check that silently edits is a check nobody trusts.

    | # | Check | Result | Detail |
    |---|---|---|---|
    | 1 | Markdown lint | pass | 0 issues, 41 files linted |
    | 4 | Line endings | **fail** | AGENTS.md: 12 CRLF lines, 160 LF |

Most checks are any repository's. A check, or a part of one, that is one
toolchain's says so where it stands, and is skipped in a repository that
holds no code of that toolchain.

State `pass`, `fail`, or `skipped` with the reason, and for every failure what
would close it. A check of a quick scrub that printed candidates is none of
the three: it is reported as so many candidates, not judged, as *Three
depths* has it. Apply fixes only when asked, and then as a separate, reviewable
change.

The script of the quick scrub, below, prints that table as it runs: a line a
check, with its result and its time, and under it what the check printed.

## Three depths

The checks do not cost alike. Most are a command and its output; two are
reading, *No rule stated twice* and *`TODO.md` is still true*, and what they
cost grows with what there is to read. In a repository of some ninety
documents, 680 KB, the commands took under half a minute, run as one script,
and the reading most of half an hour and several hundred thousand tokens. So a
scrub has a depth, and the cheap one is the one that runs unasked.

| Depth | What runs | What it costs |
|---|---|---|
| **quick** | every check that is a command; for the two that are reading, the signals a command can give, reported as candidates | seconds to minutes, whatever the size |
| **deep** | quick, and the two reading checks in full | the documents read once or more: their bytes over four is the least of it in tokens |
| **full** | deep, and what needs a build: the build, the tests, the licences, the lock files | a build and a run of the tests besides |

- **The quick scrub's commands are one script**,
  `agentics/scripts/scrub.sh`, run from anywhere in the repository. It
  runs every check that is a command at once, ends each as `pass`,
  `fail`, candidates or `skipped` with the reason, and exits 1 where one
  failed. It needs `git` and `perl`, and stops without them; any other
  tool a check needs, the lint, `dotnet`, `gh`, is that check's, and a
  check whose tool the machine has not got is skipped while the rest still
  run. Given numbers, it runs those checks alone. Run whole, it ends by
  naming what it did not run: check 6 and the index of check 7, read by
  hand beside it, and the two claims of check 9 that have no command yet.
- **`--gate` is the part fit to run before every push**: the checks that
  print nothing where all is well and need neither a toolchain's SDK nor
  the network, which are the lint, links, placeholders, line endings,
  paths and addresses, rows twice, root files, derived work, and files
  that are built or huge. What any
  of them prints is a finding, so the gate fails on it. It takes about as
  long as the lint.
- **A scrub nobody asked for is quick.** After a move or a rename,
  before a release, as a step of another procedure: quick, always.
- **Asked to scrub, with nothing that says how deep: ask.** Say what each
  costs here, from the size of the documents (`optimize.md`, *Measure*)
  and from the last deep scrub where its cost is known, and take the
  answer. Do not choose deep, or full, on a guess.
- **A deep scrub may be given a scope**: a folder, or the documents a
  branch changed. The reading checks then read those and what they cite,
  and the report says what was not read.
- **Who reads is decided by how much there is to read.** Before the
  reading starts, measure what is in scope: its bytes over four, in tokens
  ([`optimize.md`](optimize.md), *Measure*), and as much again for the code
  the claims are checked against.
  - **Well under half of the session's context: the scrub's own session
    reads it all.** One reader sees every pair, judges alike throughout,
    and loses nothing in a hand-off.
  - **More than that, and still within one reading: one agent is given
    all of it**, or the session reads area by area and writes each finding
    into the report as it is found, so that a summary of the session loses
    nothing.
  - **Too much for one reading: it is divided by what divides.** Check 10
    by plan file or section, each read against the code on its own; check
    9 by candidate pairs or by subject, never by folder alone, since a pair
    split across two folders would be seen by no one. Then one session
    reads every finding together.
  - **Whoever reads changes nothing.** An agent is told what to check each
    claim against, gives the file and the name it found as evidence, and
    marks what it read apart from what it inferred; what it reports is
    checked against the code before anything is changed on its word.
  - **The report says what was measured and which way was taken.**
- **The report says its depth first**, and names what that depth did not
  look at. A check that gave candidates says so, with their number: `9
  candidates, not judged`, and never `pass`. A quick scrub that finds
  nothing has not found the documents true.
- **A deep scrub's report ends with what it cost**, the time and the
  documents read, so that the next one can be asked for knowingly.
- **Check 5 reads too, and is in the quick scrub with a bound.** Its sweep
  for paths and addresses prints findings; its sweep for communications
  prints candidates, read at any depth. Names, which no command
  finds, are read in what the range under review changed and in its commit
  messages; with no range, a quick scrub says that names were not read.
  The whole of the documents read for names is the deep scrub's.
- **Candidates are counted, never passed**: check 9 by the sentences it
  prints, each with the documents that have it, `7 sentences`; every
  other by its lines, `9 lines`, which for check 10 counts a section, a
  list and a line alike.
- **Check 11 is a command and then reading.** Its script is the quick
  scrub's. What it cannot print is the deep scrub's: a comment in a
  workflow that its own list has outrun, a file a test reads that no
  entry names, and what the entries with `!` take away. A quick scrub
  says of check 11 what the script printed, and never that the lists are
  true.
- **Two checks ask the host, 6 in part and 12.** A scrub that was asked
  for asks it: the script runs check 12 with `--host`. One that runs as a
  step of something else does not go to the network: it reports those as
  skipped, with that reason. The lint of
  check 1 fetches its tool where the machine has not got it; that is the
  one fetch such a scrub makes.
- **A check with no command of its own is still the quick scrub's**
  where it is a comparison of a few values, as check 6 is and the index
  of check 7. What takes reading through documents is not.
- **Full is not written yet.** What it would run is still being settled in the
  toolkit. Asked for it, run deep, then the build and the tests as `AGENTS.md`
  gives them under *Building and testing*, where there is one, and say that the
  licences and the lock files were not looked at.

## The checks

### 1. Markdown lint

`sh agentics/scripts/scrub.sh 1` runs it, at the version the script pins: the
lint on the `PATH` where it is that version, and otherwise that version fetched
by `npx`. What a build wrote, the folders the `toolchain.yaml` of each listed
toolchain names (`bin/` and `obj/` for .NET), is left out: it is ignored, and
nobody's to mend, and without that the lint fails on a machine that has built
and passes on one that has not. The check fails where the lint read more files
than git has, a folder of output it still reads.

**The script reads the `Summary:` line, not the exit code — and the
`Linting:` line above it.** `Summary: 0 issues in 0 files` counts the files
*with issues*, so it reads the same when every file is clean and when the
pattern matched no file at all. `Linting: N files` is how many were looked
at; zero there is a failed check, not a clean one, and the usual cause is a
pattern the shell or the working directory did not resolve. The
configuration is `.markdownlint.yaml`; every rule left enabled points at a
real defect.

### 2. Relative links resolve

Every `](path)` in every markdown file must point at something that
exists. `sh agentics/scripts/scrub.sh 2` runs it. It reads the documents
git tracks and those written and not yet added, and none that git
ignores, what a build or a package manager left behind.

**Code is not read for links.** Fenced and indented code blocks and inline
code spans are blanked, because a document that *describes*
this check contains link-shaped text that is not a link — this file does, and
without the filter it reports itself. Any repository whose documentation
quotes a path in backticks hits the same thing. A link with a title after its
path is followed, and a footnote, `[^name]: text`, is no link.

Template files are the other exception: `agentics/templates/*` link into the
repository they are copied into, not the place they sit, and the check
leaves them out.

So is the index of the repository's own rules, `docs/rules/AGENTS.md` by
default: its links are written from the repository's root, because the sync
copies its rows into the root `AGENTS.md`. The check resolves those
links from the root, for the index of each folder `rules.local` in
`.agentics.yaml` names, as the sync reads them. Never rewrite those links
to resolve from where the index sits: the next sync would copy rows that
lead nowhere.

**A link that leaves the repository is a finding, whether or not its file
is there:** one that climbs above the root, to a sibling repository or a
folder beside it, and one with an absolute path. On the machine it was
written on it resolves, so a check of existence alone passes it; for
everyone else it leads nowhere, and it names a layout that is the
machine's ([`security-reminders.md`](security-reminders.md)). Another
repository is reached by its address, never by where it is cloned.

So the check prints nothing where every link leads somewhere inside the
repository, and what it prints is a finding.

**A link by reference is followed as one in line is**, from the line that
gives its address, `[name]: path`. **A heading named after `#` is not
followed**: the check stops at the file.
A repository that cites its decisions by their headings follows those by a
test of its own, as [`layout.md`](layout.md), *A root document that has
outgrown one read*, says.

### 3. No unfilled placeholders

`sh agentics/scripts/scrub.sh 3` runs it.

A workflow, `*.yml`, is left out on purpose: the host's own expressions
there are written between the same braces.

A `{{PLACEHOLDER}}` outside a template is a document that shipped half-written.
The same filtering applies and for the same reason: a document explaining what
a placeholder looks like has to write one down.

### 4. No mixed line endings within a file

`sh agentics/scripts/scrub.sh 4` runs it, and reads each file once. A file
with a zero byte in it is binary, as git tells one, and has no line
endings to mix: a picture is passed over.

**Whole-file LF and whole-file CRLF are both correct.** `.gitattributes` sets
`* text=auto`, so the repository stores LF and each platform checks out its
own — which of the two a working copy holds says nothing. A file containing
**both** is the defect, and it survives review because no diff renders it.

**Know what git launders and what it does not**, or this check reads as either
paranoia or a false alarm:

| The file | On commit | So a mixed file |
|---|---|---|
| ordinary, under `* text=auto` | CRLF normalized to LF | never reaches the repository — verified: a 2 CR / 3 LF file staged as 0 CR |
| exempt from normalization (`-text`) | stored byte-for-byte | **persists**, and for anything hash-verified breaks the hash it exists to prove |
| in a path or repository with no `text` attribute | stored as-is | persists |

So the finding is real in the working tree you are about to commit from, and
real for good in an exempt file.

**For .NET: `dotnet format` is the likeliest source, not a stray `sed -i`.**
When it inserts a line — the blank separator between using groups, say — it
writes that line with the OS-native ending, because nothing sets `end_of_line`
in `.editorconfig`. Measured: a pure-LF file at 0 CR and 20 LF came back from
`dotnet format analyzers` at 1 CR and 21 LF, and built green. Normally this is
invisible, since git checks out native endings too and the inserted line
matches the rest. It bites when something wrote **non-native** endings first
— an agent creating a file with LF on Windows. So after formatting a file you
created rather than checked out, run this check before committing.

### 5. Privacy

No local paths, no personal names or addresses, no credentials — in code,
comments, documentation, configuration, tests, or commit messages, example
values included. The standard is
[`security-reminders.md`](security-reminders.md); read it rather than
improvising a pattern list. A first sweep:

`sh agentics/scripts/scrub.sh 5` runs it, over what git tracks and a new
file not yet added, and never what is ignored or binary. It looks for a path
in the home of a user on any platform, an address of a mail host most people
have, and the places of the machine it runs on, read from the repository's
root: the folder under a drive the root is in, in each way it is written, or
the two folders above it on a system with one root. Nothing has to be set for
it, on the machine or in the repository, and no repository holds a machine's
layout. Beside the sweep, a path that names a drive letter is
printed as a candidate, to be made relative or a neutral example where it is
a machine's own layout ([`security-reminders.md`](security-reminders.md)).
One every machine has is passed over and may stand: under `Windows`,
`Program Files` or `ProgramData`, or written with a placeholder, `<you>`
say. A sweep of the
folder reads what a build left there too, thousands of lines from
compiled output that is ignored and never published, among which a real
finding is not seen.

It passes over the derived files of each component that `derived-work` in
`.agentics.yaml` declares: in the component, a file of the kinds its
declaration names whose tag is the component's, as check 14 reads it.
Their text is another party's, and a translated library keeps the
comments of the original, an example path among them, which the
repository may not change and which say nothing of its owner. Check 14
holds those files to their terms. The component's other files are the
repository's own and are swept as the rest are: a page, a project file,
data, and a file of the same kind that carries the repository's own tag
or none, a program written beside the derived files. A line the
repository wrote into a derived file is read at a deep scrub.

**Match the backslash with a bracket expression, `[\]`, never `\\`.** Escaping
a backslash inside an alternation is fragile: `grep -E` reads `\\(` as an
escaped literal paren, the groups fall apart, the `|` regroups at the top
level, and one branch degrades to the bare text `dev)`. The pattern then
matches ordinary prose while still looking correct. That is not hypothetical —
the first run of this check reported the URL `https://www.sigstore.dev)` as a
Windows path. A bracket expression has no escaping to get wrong.

Findings here are reported, never quietly deleted: a real credential in history
needs rotating, not removing.

**And names, when `publish-safe` is `true`.** There is nothing to grep for, so
read: other repositories, projects, customers, systems, or people named rather
than referred to by role, in documents and in the commit messages of the range
under review. The rule and its one test — is the name already in the tracked
files — are in [`security-reminders.md`](security-reminders.md), *Names that
are not yours to publish*.

**And communications, when `publish-safe` is `true`.** A repository cites
what another party publishes, and says nothing of what passed between that
party and its owner: [`security-reminders.md`](security-reminders.md),
*Communications that are not yours to publish*. A sweep of the tracked
files and of the commit messages of every branch looks for the wording that
gives one away.

The script runs that sweep with check 5, where `publish-safe` is not
`false`.

Most of what it prints is ordinary prose, a figure "confirmed by" a test:
a line is a finding where it speaks of what passed between the owner and
another party, or gives that party a stance it has not published. The
text of change requests and tickets is read the same way, on the host. A
finding in a commit message or on the host cannot be mended by a change
to a file, and is reported as such. A detail the owner allowed is found
with the rest, and nothing in the repository says it was allowed: the
owner's word settles that finding, never a mark in the file.

### 6. `.agentics.yaml` still tells the truth

It records what was chosen at initialization. A repository drifts away from it
silently, because nothing enforces it:

| Setting | Check against |
|---|---|
| `licence` | the `LICENSE` file — present, and the same licence |
| `copyright-holder` | the holder named in `LICENSE` or `NOTICE` |
| `toolchains` | the actual tree: every toolchain listed has code here, and no code is of one that is not. `dotnet` is known by a `.csproj`, `go` by a `go.mod`, and the folder that holds one says which its component is. A file that still says `framework` is from before the list; the next sync renames the key |
| `layout` | the actual tree: `standalone` has its one component at the root, for .NET a solution there; `monorepo` has category folders and no component at the root. Where `toolchains` is empty: `standalone`, no component anywhere and no category folder |
| `delivery.pipeline` | the pipeline files git tracks: `none` has none, a host's name has that host's |
| `role` | `organization` has the profile at the host's path, `docs/organization.md`, and no toolchain; `none` has neither file |
| `organization.name` | the owner of the remote, where that is an organization, which the host's file says how to tell, for GitHub [`organization/github.md`](organization/github.md); empty where the repository belongs to none. A repository moved in and never told so still has the former owner's, or none |
| `organization.rules` | an address: it answers, and `AGENTS.md` has the row that names it, outside the block. A path: the file is there. Empty: no such row, which beside a name says the organization has no rules of its own. [`organization/organization.md`](organization/organization.md), *A repository that belongs to one* |
| `derived-work.components` | the tree: each folder it names is there. What the folders hold is check 14 |

### 7. `AGENTS.md` index is complete in both directions

Every document under `agentics/rules/` is **reachable** from the table, and
every row's link resolves. The documents of a toolchain the repository does not
list are the exception: they are shipped and have no row, and its manifest,
`agentics/templates/<toolchain>/manifest`, names them. A document nobody can
arrive at will not be read, and a row pointing at nothing teaches an agent to
distrust the table.

    find agentics/rules -name '*.md' | sort
    grep -oE '\(agentics/rules/[^)]*\.md\)' AGENTS.md | tr -d '()' | sort -u

**And no row twice.** A table row that appears more than once is a local index
repeating a toolkit row; nothing else flags it.

`sh agentics/scripts/scrub.sh 7` runs it.

The row that heads a table, the one with a line of dashes under it, is
passed over: two tables of one shape have the same heading, and it is no
row said twice. What the check prints is a finding.

**The block between the `agentics:guidelines` comments is generated.** A
finding inside it is fixed at its source — the toolkit's template, or the
index under `docs/rules/` — and by re-running the sync, never by editing the
block; a row the repository typed into it by hand is itself a finding, because
the next sync removes it. [`layout.md`](layout.md), *The toolkit's rules and
the repository's*. A local index links relative to the repository root, where
its rows land, so check 2 resolves its links from there.

**Reachable, not listed.** Several documents are deliberately reached through
another — the C# and markdown checklists via `coding/code-review.md`, each host
file via the rule document that names it. A document missing from the table is
only a finding if nothing in the table leads to it, so follow the links one hop
before reporting. The reverse direction has no such nuance: a row whose target
does not exist is always a defect.

### 8. Baseline drift

For .NET, and for a machine that has its SDK: skipped, saying which, without
either. Three files were forked from `dotnet new` templates and carry a marker
naming the SDK they were captured from and the SHA-256 of the pristine
original: `.editorconfig`, `.gitignore`, `.gitattributes`.

`sh agentics/scripts/scrub.sh 8` runs it: each file's template, the one
its marker names, is written anew in a scratch folder and hashed.

**Hash the newline-normalized bytes, never the raw file** — `dotnet new` emits
CRLF while `* text=auto` checks out LF elsewhere, so a raw hash false-positives
on every non-Windows machine.

**On a mismatch, stop and report; do not regenerate and do not merge.** Say
which file drifted and the recorded SDK against the installed one, and let the
user decide. It matters most for `.editorconfig`, whose reconciliation with the
ruleset depends on the generated content; for the other two the repository's
changes are additive, so drift is informational.

### 9. No rule stated twice

Two documents stating the same rule is a drift hazard, not merely length: the
copies diverge, and nothing marks which one is authoritative. Read for it rather
than grepping — the duplicates that matter are paraphrases, not copy-paste.

Three shapes worth reporting:

| Shape | Why it matters |
|---|---|
| The same rule, stated in full in two documents | they will drift, and a reader cannot tell which won |
| A document restating what the document it links to already says | the summary goes stale while the link stays correct |
| An instruction for something that no longer exists | it reads as current, and costs a reader the time to find out otherwise |

The fix is a pointer, not a second copy: name the document that owns the rule
and delete the restatement. Report these; deciding which copy is authoritative
is the user's call, not a mechanical one.

**Not every copy is a finding.** A copy kept on purpose is passed over,
and for the rest the question is whether one copy must change when the
other does: [`coding/where-facts-live.md`](coding/where-facts-live.md),
*Said twice on purpose*, has the cases and the test.

A pointer is a claim too, and these two are mechanical
([`coding/where-facts-live.md`](coding/where-facts-live.md)): every heading a
comment or a document names exists in the document it names, and every type,
member or setting a document names exists in the code. Report each that does
not; the home moved or was renamed, and the pointer was not in the same
change.

**This is about duplication, not brevity.** The scrub reports the duplicate;
shortening documents, whether by removing redundancy or because a model would
probably behave correctly without the instruction, is
[`optimize.md`](optimize.md), which says why the second is a different and far
riskier operation.

**In a quick scrub** this check gives candidates and reads nothing. A
sentence of twelve words or more that stands in two documents, one of them
the repository's own, is printed as it is written, with the documents, by
`sh agentics/scripts/scrub.sh 9`.

A sentence is the same whether it stands in a paragraph or heads an item of
a list, at any depth. Code, tables and headings are not compared, nor is a
sentence that is a citation and little else, a document's name and the
title of what it has in italics: two documents that cite one passage have
said nothing twice. A sentence in bold is compared as any other. It finds
what was copied, a rule's own words in a second place and a line that three
pages each carry, and none of what was said again in other words, which is
the larger part and the deep scrub's. A copy kept on purpose is found
too, a line every document of one kind has from its template among them,
and is judged by the cases above. The two
mechanical claims above, a heading that is named and a name of the code,
have no command in the script yet: a quick scrub names them as not run,
and a deep scrub reads for them.

### 10. `TODO.md` is still true

Read every entry and ask whether it is still open. An entry that is done, or
that describes a state the repository has left, is worse than no entry: it is
the file agents are told to trust for what is unfinished. Report the stale ones
rather than deleting them — closing an item is the user's call.

The same reading applies to `PLANNED.md` where the repository has one: an
entry that describes what has since shipped, or an approach since dropped.
A plan is read against the code and not against memory, section by
section, each put in one of four: built, built in part, still open, or
said otherwise than the code now has it. Four things are looked for by
name:

- **An ordered list with finished steps still in it**, or with a step
  marked as next that was done.
- **A list of what is not handled yet that the code has outgrown in the
  other direction:** what the code refuses and the list does not name.
  The code's own messages are the list to compare with.
- **One fact said differently in several files**, a test's failure, a
  count, an option's name, each as it was when that file was last
  touched.
- **A question the plan asks that has since been answered**, a
  measurement to make that was made among them. It leaves the plan, and
  [`coding/measuring-speed.md`](coding/measuring-speed.md), *What is
  written down*, has where its answer goes.

A comment in a project file or a settings file that names a section of a
document goes stale as a document does, and is read with it.

Where the plan is long, who reads it is decided by its size, as *Three
depths* has it.

Where the order of the work has itself become what cannot be found, that
is the sign for a roadmap: [`layout.md`](layout.md), *A roadmap, where the
plan has outgrown its file*. A `ROADMAP.md` that is there is read as the
plan is, and for two things of its own: a stage that is done and still
stands among those to come, and an order the other documents no longer
follow.

**A decision that later work has overtaken is a finding, and so is a
plan that quietly took the new answer.** Where something built since
makes an earlier decision wrong, the plan is to say what was decided,
what changed, and what the answers now are, with the choice in `TODO.md`
until it is made.

**A reversed decision is the cheap moment.** When a change abandons an
approach that the documents had named — a design replaced, a planned slice
dropped for another — search for the abandoned approach's own words in that
same change, not at the next scrub:

    grep -rn --include='*.md' -i '<the abandoned term>' .

The sentences it finds are rarely the entry about the decision itself, which
gets rewritten. They are the other entries that leaned on it: a "close by"
that names the dropped slice as next, a pending item waiting on work that
will now never happen.

**In a quick scrub** this check gives candidates and reads nothing. Three
signals, each tried where the answers were known: together they found the
two designs that still began "not built yet", the one list whose steps
were all done, and the three pages that said the product did not do what
it does. They did not find an entry of `TODO.md` that had gone stale;
nothing a command can see tells that, and it is the deep scrub's.

**Which documents are plans, and which words say done, are the
repository's.** `sh agentics/scripts/scrub.sh 10` runs the signals with
five values, whose defaults are the words of one repository's documents:
`plans`, the documents that hold what is planned; `built` and
`notbuilt`, how a plan says a thing is done and not done; `notdone`, how
another document says something is not done; and `skip`, the documents
whose own subject that is. The script has each, with what it means.

A repository whose plans have other names, that says "done" and "to do"
otherwise, or that has a document of what it does not support, gives its
own five in the `scrub:` block of its `.agentics.yaml`, where the script
reads them however it is run, a sync's gate among the ways; a value in the
environment wins for one run:

    scrub:
      plans: 'PLANNED.md'
      skip: '^agentics/|TODO\.md|PLANNED\.md|UNSUPPORTED\.md'

Where it has none and the signals print nothing, the report says which
words were looked for: silence from the wrong words is not a finding of
nothing.

First, whether the values fit this repository at all, which costs nothing
and is printed only where they do not.

One of the plans that is not there is nothing to say: a roadmap is
optional, and a plan is in parts only where it was parted. None of them
there is. A line from either says that the signals after it are silent
for no good reason: the plans are kept
elsewhere, or say "done" in another word, a heading `Done` or `built` in
small letters. A plan that holds only
what is not built never says "done" at all, and the second line is then
true of it at every scrub and no finding. The word is not simply
matched in either case by default: `built` in small letters stands in
"not built yet" too, and would make every section a candidate.

Then the three signals: a section of a plan that says both that it is
not built and that it is; a list of three steps or more, each of which
says it is built; and outside the plans, a sentence that says something
is not done, which is few lines and is looked at against what the
repository says it does.

Two kinds of line are found with the rest and are no finding: a sentence
that says another party does not support the work, which a repository made
from another's work is asked to carry, and the title of a heading that is
cited, where the heading is of something not done.

### 11. A pipeline's trigger list is still true

Skipped where the repository tracks no pipeline; one that is tracked while
`.agentics.yaml` says `delivery.pipeline: none` is a finding of check 6. A
pipeline names the paths its build reads and starts for no other
([`delivery/delivery.md`](delivery/delivery.md), *A pipeline for each kind*).
Nothing fails when the list falls behind the tree: the pipeline is only never
started for the file it does not name, and stays green from its last run.

`sh agentics/scripts/scrub.sh 11` runs it.

What a build reads is each listed toolchain's `reads`, in its
`toolchain.yaml`: for
.NET sources, projects, solutions, the build files and the lock files. A
repository that lists no toolchain is asked only `matches nothing`. The
pipelines are read as the host keeps them, and only GitHub's are read yet: on
another host, `repository.host`, the check is skipped and says so. A workflow
that no change starts, one another calls or one started by hand or by the
clock, has no list and is passed over; one that names `push` or
`pull_request` in any form is not.

It prints nothing when the lists stand, but for the last line, which it
prints for whatever is left off the publishing list on purpose. What it
prints is one of four:

| Line | Means |
|---|---|
| `on dev.yml's list and not on this one` | a path the publishing pipeline is not started by. Right for tests, `Tests.props` and a category that is never published; a finding for a root build file or a folder of published code |
| `matches nothing` | an entry for a path that was moved, renamed or never there; the folder it was meant for is the one to look for |
| `read by a build, and no entry matches it` | a project, a source, a lock file or a root build file whose change starts nothing |
| `no list` | a workflow every change starts; a finding for one that builds, not for one that is meant to |

**Then read what no entry matches**, since `read by a build` knows a build
file only by its name:

    sh agentics/scripts/scrub.sh --unmatched <workflow>

A finding there is a file some project includes by its path, a file that is
packed, or one a step of the workflow reads. Read the entries that begin
with `!` as well: each takes away what an earlier one gave, and a file a
build reads may be among them.

**Which workflow is asked what.** One that is only called by others, the
shared steps, has no list and is passed over. One that a change request
starts is to name everything a build reads, so `matches nothing` and
`read by a build` are both asked of it. One that a change request starts
and whose list names nothing a build reads builds nothing, a workflow
that lints the documents say, and `read by a build` is not asked of it:
it would be printed for every source there is. One that only a push
starts, the pipeline that publishes, names what a package is built from and
leaves out tools, samples and tests on purpose, so only `matches nothing`
is asked of it, and `on dev.yml's list and not on this one` sets its list
beside the change request's.

The entries are matched as git matches a glob, which agrees with the host
for a name, a folder and `**`. The check reads the first list of each file.

### 12. The host's packages are as private as they are meant to be

Skipped where `.agentics.yaml` says `delivery.pipeline: none`, where the
repository has no remote, and where the stored login cannot read
packages; say which. A pipeline's `ci` packages are meant to stay private
([`delivery/delivery.md`](delivery/delivery.md), *Two registries, one kind
each*), and a public one can be restored by anyone signed in to the host
until its owner makes it private, so this is looked at early.

`sh agentics/scripts/scrub.sh --host` runs it with the rest, and
`sh agentics/scripts/scrub.sh 12` alone. It prints the packages of the
repository that are not private.

The kinds of package are each listed toolchain's `packages`, in its
`toolchain.yaml`:
`nuget` for .NET. A repository whose toolchains publish none to the host, or
whose host has no check here yet, is skipped and says so. A line it prints is a
finding, and never one an agent fixes: it is the user's to say whether the
package was meant to be seen, and the user's to change on its page. A package
the list has and no project of the repository packs any more is a second
finding, a name left behind by a rename, for the user to remove.

The host has no command that says which repositories may read a package,
so that is not checked here. It shows where it matters, as a restore
refused in the pipeline of the repository that was not given leave;
[`delivery/github.md`](delivery/github.md), *When a package is first
published*, is the list that keeps it from being forgotten.

### 13. A toolchain's root files are where the list says

Skipped where `agentics/templates/` holds no toolchain's folder. Only a
toolchain that `repository.toolchains` lists has its files at the root
([`layout.md`](layout.md), *A toolchain's own layout*). Nothing fails when
the two part: a file of a toolchain that was dropped goes on being read by
whatever looks for it, and a file that was deleted is missed only by the
build that needed it.

`sh agentics/scripts/scrub.sh 13` runs it.

It prints nothing when they agree. What it prints is one of two:

| Line | Means |
|---|---|
| `a root file of <toolchain>, which is not listed` | the toolchain was dropped and its files left, or its code is here and the list was never told. Check 6 says which: it compares the list with the code |
| `missing, and <toolchain> is listed` | a file the toolchain puts at the root was removed or never copied. A finding where a build needs it; the user's to say where it was removed on purpose |

A root file that differs from its template is not a finding: the file is
the repository's, and the template is what it started from.

### 14. Derived work is marked

Skipped where `derived-work.components` in `.agentics.yaml` is empty. A
component that holds what was made from another's work declares itself
there, and each of its files says whose it is in a line among its opening
comments ([`derived-work.md`](derived-work.md), steps 3 to 5). Nothing
fails when a file loses the line: it is then read as the repository's own,
under a licence that does not cover it.

`sh agentics/scripts/scrub.sh 14` runs it.

Inside a component it reads every file of the kinds the declaration
names, and outside it every such file that names the tag; each tracked or
not, so long as git does not ignore it, and the first 40 lines of each,
all in one program. A file that is written as the project
builds and is ignored is not read here: the test of the tool that writes it
holds it, and the day such files are committed this check reads them with
nothing changed.
The line that looks for a project's licence file is .NET's.

**The line is found behind any comment mark**, and the kinds of file are
whatever the declaration names, of any language: marks made of signs, as
`//`, `#`, `--` or `<!--` are, and a mark that is one short word at the
start of the line, as `C` or `REM` is. A text file with no comments
carries the line bare.

**Outside a component it reads only the kinds the declaration names.** A
document that quotes the tag, the terms file's own sentence or a line of
`DESIGN.md`, is no derived file and is not read. A line is all it reads,
though, and it cannot tell one quoted in code from a file's own: a test
that holds the tool to its header never contains the whole tag line. It
builds that line from the tool's constant, and it pins the constant's
value once on its own ([`derived-work.md`](derived-work.md), step 4).

It prints nothing when the marks stand. What it prints is one of five:

| Line | Means |
|---|---|
| `no terms file` | the component has no file that says which terms cover what, so a package of it goes out under the repository's licence |
| `does not name the tag` | the files point at terms the terms file never mentions |
| `no tag`, or `tagged <other>` | a file of a kind the declaration names, and nobody can tell from it whose terms apply. The repository's own file takes the repository's identifier; a derived one is the tool's to mend, not the file's |
| `no project names a licence file` | a package built from the component would carry the licence identifier every package gets |
| `tagged <tag>, outside <path>` | a derived file has left its component, or a component was added and not declared. Where the file is a test that spells the tag out, the test is mended to take it from the tool |

Not checked here, and read in a review: that the terms and the
repository's reading of them are recorded, that the original is fetched
by a hash and held nowhere, and that the package says it is unofficial.

### 15. Nothing built and nothing huge is tracked

A program a compiler made, a library, an archive, or a file of several
megabytes that a tool wrote beside the code: none is written by hand, few
are meant, and one that is pushed stays in the history for good. They
arrive by `git add -A`, from a folder nobody thought of as part of the
tree. The secret scan says nothing of them, as they hold no secret.

`sh agentics/scripts/scrub.sh 15` runs it, and it is part of the gate.

It reads every tracked file's size as git keeps it, so that the line
endings of a checkout change nothing, and its first 8000 bytes, and
prints one of three:

| Line | Means |
|---|---|
| `binary: <path>` | the file has a zero byte among those, which is how git tells a binary file from text |
| `large: <path> (<n> bytes)` | it is over the limit: 1,048,576 bytes unless `scrub.largest` says another |
| `unreadable name: <path>` | the name has a line break in it, so the file was asked neither; the name is the finding, whatever the file holds |

A picture of a document, `.png`, `.jpg`, `.jpeg`, `.gif`, `.ico` or
`.webp`, is binary by nature and asked only its size: a screenshot of
many megabytes is the same accident. **What else is meant, and a large
picture that is, the repository names**, in `scrub.kept` of
`.agentics.yaml`: one extended regular expression of paths, whose files
are asked neither:

    kept: '^test/data/|\.g\.cs$'

- **A finding is a question of whether the file belongs**, before it is
  one of how to keep it. What a build or a run writes is ignored, and
  made again where it is wanted; what is fetched is fetched by a hash.
- **A file that does belong is named by where it is**, a folder of test
  data, the sources a tool generates: a pattern as wide as the reason
  and no wider. Raising `largest` instead lets every file grow.
- **The shipped `.gitignore` ignores what a compiler or a linker makes**
  wherever it lies, so that the commonest of these is never staged by
  accident; one that is meant is added with `git add -f` and named here.
- **A commit hook can ask the same of what a commit adds**, on the
  machine it is made on and before anything is pushed. The toolkit's
  guide to a machine has one.

Not checked here: what a file holds. A file of results that is small and
text passes, and whether it belongs is read in a review.

**The size is the index's and the bytes are the checkout's.** Whether a
file is binary is read from the file where it lies, so one that is
tracked and not there is asked only its size: a file deleted and not yet
committed so, and every file a sparse checkout leaves out. A checkout
that holds part of the tree has had part of this check, and the check
does not say so; the pipeline's checkout, or a whole one, has it all.
