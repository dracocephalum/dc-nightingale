# Checks on demand

Applies when a repository adds, names or changes a check that is not part
of its build: a run of benchmarks, a standard's test suite, a set of real
programs compared with a reference, the unit tests on another machine. It
applies as well before a pipeline fetches, or anything publishes, a suite
of tests or programs that is not the repository's own: *A suite that is
another's* below, which is read first.

The build itself, and what starts it, is
[`delivery.md`](delivery.md), *A pipeline for each kind*.

## What is one, and what is the build's

**The build runs what every change needs and what is quick.** A check
that is slow, or that answers a question asked only now and then, is a
pipeline of its own, started by hand.

- **It is never started by a change.** A pull request waits for the build
  and for nothing here.
- **It is started for a part as easily as for the whole.** One suite, one
  case, one machine: what is asked is usually narrow, and the whole may
  take hours.
- **It publishes no package** and reaches no registry.
- **What it finds is a reason to add a unit test**, where one would hold
  the same thing. The quick test then guards every change, and the slow
  check is not the only place a fault shows.

## One word for each kind

| Word | What it answers |
|---|---|
| `benchmarks` | how fast the code is, [`../coding/measuring-speed.md`](../coding/measuring-speed.md) |
| `conformance` | whether it passes a test suite written to check a standard or a specification, where the suite says what is right |
| `corpus` | whether real programs or documents, written for use and not as tests, give what a reference implementation gives |
| `parity` | whether what it gives is the same, bit for bit, as what an original it was made from gives |
| `platforms` | whether the unit tests pass on a machine the build does not run on |

- **A check is one of these, or the repository names a new kind** in its
  own rules, with what it answers. A word that is already here is not
  given a second meaning.
- **The two that count things are plural, the others are not**:
  benchmarks are many; conformance, parity and a corpus are each one
  thing.
- **A project of trials**, small programs kept because the way a thing
  was found is worth showing, is built and tested with the rest and is
  not a check on demand. It is named here only so that the word is not
  taken: `trials`.

## The word in three places

**The kind's word is the name of its tool, of its pipeline's file and of
the pipeline**, so that one is found from another without a search:

| Where | For `corpus` |
|---|---|
| the component that holds the tool | `tools/corpus`, [`../layout.md`](../layout.md) |
| its projects and namespaces | `<Prefix>.<Component>.Corpus` |
| the pipeline's file | `corpus.yml` |
| the pipeline's name | `Corpus` |

- **A standalone repository has no `tools/`** and names the project
  alone.
- **A kind with no tool of its own has the pipeline alone**: `platforms`
  runs the tests the build runs.
- **One pipeline for a kind, not one for each suite.** The suite is what
  the pipeline is asked for when it is started.

## What one is asked when it is started

**The same questions under the same names**, each left out where a kind
has no use for it:

| Input | Says | Left empty |
|---|---|---|
| `suite` | which collection, one of a list the pipeline's file holds | never empty: the host's page offers the first of the list, so the first is the one that costs least to run by mistake |
| `only` | one case by its name, or a pattern of names; where the kind runs a test framework, `platforms`, what that framework takes to choose tests, in its own words | the whole suite, or its sample |
| `sample` | how many cases of a large suite are taken, the same ones each time for the same number | the suite's own default, which is not the whole of a suite that takes hours |
| `runner` | the machine | the build's |

- **`suite` is a list in the file, never free text.** A pipeline fetches
  what its file names and nothing a run's input could name: an address
  given when it is started is not fetched.
- **A fetched suite is fetched at a commit or a version the file
  states**, so that two runs take the same cases.
- **A sample is drawn the same way each time**, by a rule the tool
  states, so that a result can be had again.

## A suite that is another's

**The default is the safe path, and only the repository's owner leaves
it.** A suite of tests or programs that others wrote is theirs to
license, and running it does not make it the repository's.

**The safe path**, for every suite until the owner has said otherwise for
that suite:

- **It is used on a developer's machine alone.** It is not committed, and
  no pipeline fetches it.
- **Nothing made from it is committed or uploaded**: no copy, no part, no
  translation or build of it, and no output that carries its text.
- **Nothing about it is published**: no result, no count, no name of a
  case that failed.
- **No case is copied into the repository's own tests.** What a case
  showed is written again as a small test of the repository's own.

**What leaves the safe path is the owner's word for that suite**, never
an agent's reading of a licence, never taken from what was decided for
another suite, and never from the thought that a tool which only runs
their tests takes nothing of theirs. An agent that finds no record asks,
and stays on the safe path meanwhile.

**The owner decides four things, each apart**, since a licence may allow
one and not the next:

| Question | A permissive licence, [`../dependencies.md`](../dependencies.md) | Any other, or none that is known |
|---|---|---|
| May a pipeline fetch it on a hosted runner? | usually | only on the owner's word |
| May it, or a part, be committed? | with its licence and notices, though fetching is preferred | no |
| May what is made from it be kept: an artifact, a log? | with its notices | only on the owner's word: it is derived work, [`../derived-work.md`](../derived-work.md) |
| May a result be published? | usually | only on the owner's word |

- **A permissive licence is still confirmed by the owner once**, for the
  suite: a collection often holds files under other terms than its root
  says.
- **The decision is recorded in the repository's own rules**, with the
  suite, where it is fetched from, its licence, the date, and the answer
  to each of the four. A suite with no record is on the safe path.
- **A suite goes on a pipeline's `suite` list only with its record**, in
  the same change.
- **The tool's page names each suite and its licence**, and says which
  are run by a pipeline and which on a machine alone.
- **A public repository's logs and artifacts are public.** A run that
  prints a suite's source, or uploads it, has published it. A pipeline
  prints names and counts, and uploads what the record allows.
- **A suite the owner has said may be committed is kept as it was
  published**, and a change a run needs is a patch and no edit of it:
  [`../saved-copy.md`](../saved-copy.md).
- **A reference implementation is used as a program**: it is installed
  and run, and its sources are not read into the repository's code where
  its licence is not permissive.

## What a run gives

- **What a hosted runner measured or found may be published**, where the
  suite's record allows it: the runner is the same for anyone who runs it
  again.
- **What a developer's machine measured stays on it.** It is not
  committed, and a figure from it is not written into a document.
- **A result names the processor and the system**, and never a machine or
  a person: [`../security-reminders.md`](../security-reminders.md).
- **A result names what it ran**: the commit, the suite and its version,
  and the sample.
- **A run that is always red says nothing.** A case known to fail for a
  reason that is not the code's, one that compares two times by the
  clock say, is listed in a file the runner reads, with why. Its failure
  is printed as any other and counted apart, and fails no run, so that a
  red run is one where something else failed.
- **A check that sets two programs beside each other records how long
  each took**, and gives each the same limit. A case that is slow is
  then known to be slow on which side, and a limit that is too near the
  slowest fails now and then for time alone: three times the slowest is
  a limit that still stops what hangs.

## On a host

How a pipeline is started by hand, how its run is read, and the template
for `platforms`: the host file, [`github.md`](github.md), *A check that
is started by hand*.
