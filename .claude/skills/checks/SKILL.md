---
name: checks
description: List, add, start or read a check that is started by hand and never by a change - benchmarks, a standard's test suite, a corpus of real programs, a comparison with an original, the tests on another machine - per this repository's rules for checks on demand. Reads the repository's own pipelines to know which it has.
when_to_use: When asked to run, start, re-run or read a check that is not part of the build (a corpus, a conformance suite, benchmarks, the tests on another runner or machine), what such a run found or how it compares with the last, which such checks a repository has, or to add one. The build's own pipelines, versions and packages are the delivery rules, not this.
argument-hint: list | new <kind> | run <check> [inputs] | read [<run>]
---

Checks on demand per **this repository's rules**. GitHub is the only
supported host today; for anything else, say so and stop.

## Find the rules

First `.agentics.yaml` at the repository root: `delivery.pipeline` is a
host's name or `none` - with `none` no check can run on a host, and this
skill says so and stops; `source-control.mode` says whether starting a run
asks first, by its row in the source-control rules, *For an agent*. Then
read each rule in the first location that exists. Never work from
memory.

| Rule | Initialized repository | dc-agentics toolkit |
|---|---|---|
| checks on demand - what is one, the word for each kind, what one is asked, a suite that is another's, what a run gives | `agentics/rules/delivery/checks-on-demand.md` | `repo/payload/agentics/rules/delivery/checks-on-demand.md` |
| the host file - how one is written, started and read | `agentics/rules/delivery/github.md`, *A check that is started by hand* | `repo/payload/agentics/rules/delivery/github.md` |
| source control - what an agent may do on the host without asking, the row for starting a check | `agentics/rules/source-control/source-control.md`, *For an agent* | `repo/payload/agentics/rules/source-control/source-control.md` |
| another's work kept to be run, and its patches | `agentics/rules/saved-copy.md` | `repo/payload/agentics/rules/saved-copy.md` |

Then the repository's own: its rules index, and the page of the tool the
check runs, which say what its inputs mean here and when it is to be run.

## Actions from `$ARGUMENTS`

| Argument | Do | Where the procedure is |
|---|---|---|
| `list` | name the checks the repository has, each with its kind, its inputs and when it last ran | host file, *Starting one, and reading what it found* |
| `new <kind>` | add a check of that kind: its tool, its pipeline and its name | checks on demand, *One word for each kind* and *The word in three places*; host file, *A check that is started by hand* |
| `run <check> [inputs]` | start it, wait for it, and report what it found | host file, *Starting one, and reading what it found* |
| `read [<run>]` | report what a run found, the last one where none is named, beside the run before it | host file, *Starting one, and reading what it found* |

With no argument, or with words that are none of these, take what was
asked in plain language and do the nearest of the four.

## Always

A suite that is another's is fetched, committed or published only on the
owner's recorded word for that suite: checks on demand, *A suite that is
another's*. A run is started with the inputs that were asked for and no
others, and the report says which they were. What a run found is read
from its summary and what it kept, never guessed from its colour, and a
run that did not finish is reported as not finished.
