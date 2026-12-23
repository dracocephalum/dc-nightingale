---
name: scrub
description: Sweep this repository for inconsistency and drift - markdown lint, unresolved links, unfilled placeholders, mixed line endings, privacy, settings that no longer match reality, an incomplete AGENTS.md index, a rule stated twice, stale TODO entries, a pipeline's trigger list that fell behind the tree, a package on the host that is not private, a toolchain's root files that do not match the list, derived work that lost its mark, a tracked file that is built or huge, and drift in the files forked from dotnet new templates. Reports; does not fix.
when_to_use: When asked to scrub, sweep, audit, or health-check a repository; to look for drift, staleness, or inconsistency; or after a move, rename, or restructure.
argument-hint: "[quick|deep|full] [paths...]"
---

A consistency and drift pass. **Not a bug hunt** - that is the built-in
`/code-review`. **Not a rules review** - that is `/review`. **Not about what
the documents cost to read** - that is `/optimize`. Building, testing
and dependency licences are outside the quick and the deep scrub, so the
quick one stays cheap enough to run without deciding to.

## Which depth

`quick` runs every check that is a command and gives candidates for the two
that are reading; `deep` reads for those two as well; `full` adds a build
and the tests. Asked to scrub with no depth said: **ask which**, with what
each costs here, and do not go deep on a guess, unless the standard you
follow decides it, as the toolkit's does. A scrub that is a step of
something else is `quick`. The standard below has the rest under *Three
depths*.

The quick scrub's commands are one script, `agentics/scripts/scrub.sh`, and
in the toolkit `repo/payload/agentics/scripts/scrub.sh`: run it, never the
checks from memory. `--gate` runs only the checks fit to run before a push.

## Find the standard

1. `agentics/rules/scrub.md` - an initialized repository
2. `repo/scrub.md` - the dc-agentics toolkit, which adds its own checks on top
   of `repo/payload/agentics/rules/scrub.md`

Read the first that exists and follow it as written. Never scrub from memory:
the checks exist because each one caught something that review did not.

## Scope

The quick scrub is the whole repository, always: most checks are
repository-wide by nature, and a narrowed pass reported as clean is worse
than no pass. A deep one may be given a scope, as the standard says, and its
report says what it did not read. If `$ARGUMENTS` names paths, run everything
and lead the report with those.

## Report

A findings table - number, check, `pass` / `fail` / candidates / `skipped`, and
detail - with what would close each failure; candidates are counted, never
passed. **Change nothing.** Fixes happen only when asked,
as a separate reviewable change, and a baseline drift is a decision for the user
rather than a file to rewrite.
