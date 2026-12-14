# Markdown review checklist

Applies after the general pass in [`../code-review.md`](../code-review.md), to
documentation and to agent-facing files — `AGENTS.md`, anything under
`agentics/rules/` or the repository's own `docs/rules/`, skill shims. Two
layers: mechanics, then content.

## Mechanics — run the linter, do not eyeball

    sh agentics/scripts/scrub.sh 1

It is check 1 of [`../../scrub.md`](../../scrub.md), and the script holds
the command: a pinned version of the lint, so a new release cannot change
the verdict mid-review, and what a build wrote left out. It reads the
`Summary:` line, since the exit code says pass or fail and nothing about
how much, and prints the issues.

**This checklist is about files.** Issue bodies, change-request descriptions
and review comments are not files: the host renders every newline in them as a
line break, so they are written unwrapped, one paragraph per line. See
[`../../source-control/source-control.md`](../../source-control/source-control.md),
*Opening a change request*.

The repository ships `.markdownlint.yaml`; it relaxes line length for prose
and disables table-style rules that add nothing. What remains is real:
broken tables (`MD056`), lists glued to paragraphs (`MD032`), spaces inside
code spans (`MD038`), a line that accidentally starts with `-` and becomes a
bullet. Fix these; do not argue with them.

## Content — what a linter cannot judge

For any document an agent will act on:

| Check | Why |
|---|---|
| **The trigger is stated** — "when you are X" / "applies when Y" — on the first screen, before the scope | a rule with no trigger is applied everywhere or nowhere |
| **Decision first, rationale after** | a truncated read still gets the rule |
| **No duplication** of a rule stated elsewhere, in another file or the same one | two copies drift; link instead, unless a copy is kept on purpose ([`../where-facts-live.md`](../where-facts-live.md), *Said twice on purpose*) |
| **Commands were run**, not typed from memory | a snippet that has never executed is a liability |
| **No placeholders left** — `{{…}}`, `TBD`, `TODO`, `(path)` | a template that shipped unfilled |
| **No local paths, personal data, or secrets** | [`security-reminders.md`](../../security-reminders.md) — it will be pushed |
| **Portable shell** — POSIX `sh`, no GNU-only flags, no backslash paths | the reader may not be on Windows |

## Structure — is it shaped for an agent?

An agent reads a document to decide *whether it applies* and *what to do*,
usually under a token budget and often only partially. Judge the shape, not
just the words:

| Check | Pass looks like |
|---|---|
| **Headings name tasks, not topics** | "Adding a project", "Verify" — not "Projects", "Misc" |
| **Lookups are tables, rules are bullets, rationale is prose** | a smell→rule table beats three paragraphs; a rule is one bullet |
| **Runnable things are code blocks that run as written** | no `$` prompts, no prose inside a command; placeholders in angle brackets are called out |
| **References resolve mechanically** | relative links from the file's own directory, or repository-root-relative paths in text; never "see above", "as discussed", "the earlier section"; a dead link is a rule nobody reaches |
| **Every procedure ends in a verification** | a command and what its output must contain |
| **Size matches load frequency**, as a target for shrinking | an always-loaded `AGENTS.md` aims at about 200 lines, and a rule read on demand at about 400, since every always-loaded line costs every session. Past the target, shrink first: compact, and replace what is said elsewhere by a pointer. Split only as a last resort, and then by trigger, never by size |
| **Format is the cheapest that carries the meaning** | terse markdown; JSON/YAML only for genuinely tabular data (measured: JSON costs ~1.6× the tokens of the same rules as bullets, base64 ~3×) |

Findings here are `suggestion` unless the document cannot be acted on
mechanically — an unresolvable reference or a command that does not run as
written is an `issue`.

Link check: check 2 in [`../../scrub.md`](../../scrub.md), run by
`sh agentics/scripts/scrub.sh 2`, whose script is the only one. It
filters code blocks and inline code first, because a document that
describes a link check contains link-shaped text that is not a link; its
exceptions, the templates and the index of the repository's own rules, are
there.

## Labels

Mechanics findings are `todo` (fix, no discussion). A missing trigger, a
duplicated rule, or an unverified command is an `issue`. Wording preferences
are `nitpick` and never block.
