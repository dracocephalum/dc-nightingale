# Scrub — recurring consistency and drift checks

Applies when asked to scrub, sweep, audit, or check this repository for
consistency or drift; and as a matter of routine after a move or rename, before
a release, and whenever the toolchain has moved underneath the repository.

**This finds inconsistency, not bugs and not rule violations.** The bug pass is
the built-in `/code-review`; the rules pass is
[`coding/code-review.md`](coding/code-review.md). What the documents cost to
read, and making them smaller, is [`optimize.md`](optimize.md), and no part of
it runs here. Building and testing are in
`AGENTS.md` under *Building and testing*, and are deliberately not repeated
here: a scrub should be cheap enough to run without thinking about it.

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
would close it. Apply fixes only when asked, and then as a separate, reviewable
change.

## The checks

### 1. Markdown lint

    npx --yes markdownlint-cli2@0.23.2 "**/*.md" "#node_modules"

**Read the `Summary:` line, not the exit code — and the `Linting:` line above
it.** `Summary: 0 issues in 0 files` counts the files *with issues*, so it
reads the same when every file is clean and when the pattern matched no file
at all. `Linting: N files` is how many were looked at; zero there is a failed
check, not a clean one, and the usual cause is a pattern the shell or the
working directory did not resolve. The configuration is `.markdownlint.yaml`;
every rule left enabled points at a real defect.

### 2. Relative links resolve

Every `](path)` in every markdown file must point at something that exists:

    find . -name '*.md' -not -path './node_modules/*' | while read -r f; do
      sed -e 's/^    .*$//' -e 's/`[^`]*`//g' "$f" \
        | grep -oE '\]\([^)#][^)]*\)' | sed 's/^](//;s/)$//' | while read -r l; do
          case "$l" in http*|mailto*) continue;; esac
          [ -e "$(dirname "$f")/${l%%#*}" ] || echo "$f -> $l"
        done
    done

**The two `sed` expressions are not optional.** They blank indented code blocks
and strip inline code spans, because a document that *describes* this check
contains link-shaped text that is not a link — this file does, and without the
filter it reports itself. Any repository whose documentation quotes a path in
backticks hits the same thing.

Template files are the other exception: `agentics/templates/*` link into the
repository they are copied into, not the place they sit. Note them and move
on.

### 3. No unfilled placeholders

    for f in $(git ls-files '*.md' '*.yaml' | grep -v 'agentics/templates/\|\.template\.md'); do
      sed -e 's/^    .*$//' -e 's/`[^`]*`//g' "$f" | grep -n "{{" | sed "s|^|$f:|"
    done

A `{{PLACEHOLDER}}` outside a template is a document that shipped half-written.
The same filtering applies and for the same reason: a document explaining what
a placeholder looks like has to write one down.

### 4. No mixed line endings within a file

    for f in $(git ls-files); do
      cr=$(tr -dc '\r' < "$f" | wc -c); lf=$(tr -dc '\n' < "$f" | wc -c)
      [ "$cr" = "$lf" ] || [ "$cr" = 0 ] || echo "mixed: $f ($cr CR, $lf LF)"
    done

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

**For .NET: `dotnet format` is the likeliest source, not a stray `sed -i`.** When it
inserts a line — the blank separator between using groups, say — it writes
that line with the OS-native ending, because nothing sets `end_of_line` in
`.editorconfig`. Measured: a pure-LF file at 0 CR and 20 LF came back from
`dotnet format analyzers` at 1 CR and 21 LF, and built green. Normally this is
invisible, since git checks out native endings too and the inserted line
matches the rest. It bites when something wrote **non-native** endings first —
an agent creating a file with LF on Windows. So after formatting a file you
created rather than checked out, run this check before committing.

### 5. Privacy

No local paths, no personal names or addresses, no credentials — in code,
comments, documentation, configuration, tests, or commit messages, example
values included. The standard is
[`security-reminders.md`](security-reminders.md); read it rather than
improvising a pattern list. A first sweep:

    grep -rniE '[a-z]:[\](users|dev)|/(home|users)/[a-z]|@(gmail|outlook|hotmail)\.' .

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
files and of the commit messages of every branch, for the wording that
gives one away:

    said='(settled|confirmed|agreed|cleared|approved|arranged|discussed) (with|by) |they (agreed|confirmed|approved|allowed|answered|replied|said|told)|(told|wrote|emailed|asked) (us|them)|their (answer|reply|approval|permission|consent|email|letter)|permission (from|of) |(gave|granted) (us )?permission|their go-ahead|go-ahead (from|of|by) |(gave|got|had|given) (us )?(the|a|their) go-ahead'
    git grep -niE "$said" -- . ':!agentics'
    git log --all -i -E --grep="$said" --format='%h %s'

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
| `role` | `organization` has the profile at the host's path, `docs/organization.md`, and no toolchain; `none`, or the key absent, has neither file |
| `organization.name` | the owner of the remote, where that is an organization, which the host's file says how to tell, for GitHub [`organization/github.md`](organization/github.md); empty where the repository belongs to none. A repository moved in and never told so still has the former owner's, or none |
| `organization.rules` | an address: it answers, and `AGENTS.md` has the row that names it, outside the block. A path: the file is there. Empty: no such row, which beside a name says the organization has no rules of its own. [`organization/organization.md`](organization/organization.md), *A repository that belongs to one* |
| `derived-work.components` | the tree: each folder it names is there. What the folders hold is check 14 |

### 7. `AGENTS.md` index is complete in both directions

Every document under `agentics/rules/` is **reachable** from the table, and every
row's link resolves. The documents of a toolchain the repository does not
list are the exception: they are shipped and have no row, and its manifest,
`agentics/templates/<toolchain>/manifest`, names them. A document nobody can arrive at will not be read, and a row
pointing at nothing teaches an agent to distrust the table.

    find agentics/rules -name '*.md' | sort
    grep -oE '\(agentics/rules/[^)]*\.md\)' AGENTS.md | tr -d '()' | sort -u

**And no row twice.** A table row that appears more than once is a local index
repeating a toolkit row; nothing else flags it:

    grep '^| ' AGENTS.md | sort | uniq -d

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

For .NET, and for a machine that has its SDK: skipped, saying which,
without either. Three files were forked from `dotnet new` templates and carry a marker naming
the SDK they were captured from and the SHA-256 of the pristine original:
`.editorconfig`, `.gitignore`, `.gitattributes`.

    dotnet new <name> -o <scratch>
    tr -d '\r' < <scratch>/<file> | sha256sum       # macOS: shasum -a 256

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

### 10. `TODO.md` is still true

Read every entry and ask whether it is still open. An entry that is done, or
that describes a state the repository has left, is worse than no entry: it is
the file agents are told to trust for what is unfinished. Report the stale ones
rather than deleting them — closing an item is the user's call.

The same reading applies to `PENDING.md` where the repository has one: an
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

Where the plan is long, the reading may be given to an agent that changes
nothing: it is told what to check each claim against, asked for the file
and the name it found as evidence, and asked to mark what it read apart
from what it inferred. What it reports is checked against the code before
anything is changed on its word.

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

### 11. A pipeline's trigger list is still true

Skipped where the repository tracks no pipeline; one that is tracked while
`.agentics.yaml` says `delivery.pipeline: none` is a finding of check 6. A pipeline
names the paths its build reads and starts for no other
([`delivery/delivery.md`](delivery/delivery.md), *A pipeline for each
kind*). Nothing fails when the list falls behind the tree: the pipeline is
only never started for the file it does not name, and stays green from its
last run.

    triggers() {
      awk '{ sub(/\r$/, "") }
           /^ *paths:/ { if (seen) exit; seen = 1; next }
           seen && /^ *(#|$)/ { next }
           seen && /^ *- / { sub(/^ *- */, ""); gsub(/["\047]/, ""); print; next }
           seen { exit }' "$1"
    }

    for w in $(git ls-files '.github/workflows/*.yml'); do
      grep -q '^  workflow_call:' "$w" && ! grep -q -E '^  (push|pull_request):' "$w" && continue
      [ -n "$(triggers "$w")" ] || { echo "$w: no list, so every change starts it"; continue; }
      triggers "$w" | grep -v '^!' | while read -r p; do
        [ -n "$(git ls-files -- ":(glob)$p")" ] || echo "$w: matches nothing: $p"
      done
      grep -q '^  pull_request:' "$w" || continue
      git ls-files -- . $(triggers "$w" | grep -v '^!' | sed 's/^/:(exclude,glob)/') \
        | grep -v '^agentics/' \
        | grep -E '\.(cs|csproj|slnx?|props|targets|ruleset)$|(^|/)(packages\.lock\.json|BannedSymbols\.txt|\.editorconfig|\.gitattributes|global\.json|nuget\.config|stylecop\.json)$' \
        | sed "s|^|$w: read by a build, and no entry matches it: |"
    done

    # What the change request's list has and the publishing one lacks.
    d=.github/workflows/dev.yml; c=.github/workflows/ci.yml
    if [ -f "$d" ] && [ -f "$c" ]; then
      triggers "$d" | grep -v -e '^!' -e '^\.github/workflows/' | while read -r p; do
        triggers "$c" | grep -qxF -- "$p" || echo "$c: on $d's list and not on this one: $p"
      done
    fi

The names the script takes for what a build reads, in its long `grep -E`
line, are .NET's: sources, projects, solutions, the build files and the
lock files. Another toolchain's are added to that line when the repository
holds its code.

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

    git ls-files -- . $(triggers <workflow> | grep -v '^!' | sed 's/^/:(exclude,glob)/')

A finding there is a file some project includes by its path, a file that is
packed, or one a step of the workflow reads. Read the entries that begin
with `!` as well: each takes away what an earlier one gave, and a file a
build reads may be among them.

**Which workflow is asked what.** One that is only called by others, the
shared steps, has no list and is passed over. One that a change request
starts is to name everything a build reads, so `matches nothing` and
`read by a build` are both asked of it. One that only a push starts, the
pipeline that publishes, names what a package is built from and leaves
out tools, samples and tests on purpose, so only `matches nothing` is
asked of it, and `on dev.yml's list and not on this one` sets its list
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

    repo="$(gh repo view --json nameWithOwner --jq .nameWithOwner)"
    owner="${repo%%/*}"
    case "$(gh api "users/$owner" --jq .type)" in Organization) scope="orgs/$owner" ;; *) scope="users/$owner" ;; esac
    gh api --paginate "$scope/packages?package_type=nuget" \
      --jq ".[] | select(.repository.full_name == \"$repo\") | \"\(.name) \(.visibility)\""

`nuget` is the host's name for .NET's packages; a toolchain that publishes
no package to the host has nothing here to list. Every line is to end in
`private`. A line that ends otherwise is a
finding, and never one an agent fixes: it is the user's to say whether
the package was meant to be seen, and the user's to change on its page. A package the list has and no project of
the repository packs any more is a second finding, a name left behind by
a rename, for the user to remove.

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

    toolchains=$(awk '{ sub(/\r$/, "") } /^  toolchains:/ {
      v = $0; sub(/^[^:]*:[ \t]*/, "", v); sub(/[ \t]*#.*$/, "", v)
      gsub(/[][ "]/, "", v); gsub(/,/, "\n", v); print v; exit }' .agentics.yaml)
    for m in agentics/templates/*/manifest; do
      [ -f "$m" ] || continue
      tc=$(basename "$(dirname "$m")"); root="agentics/templates/$tc/root"
      [ -d "$root" ] || continue
      listed=$(echo "$toolchains" | grep -cx "$tc")
      (cd "$root" && find . -type f) | sed 's|^\./||' | while read -r f; do
        if [ "$listed" = 0 ] && [ -e "$f" ]; then echo "$f: a root file of $tc, which is not listed"; fi
        if [ "$listed" != 0 ] && [ ! -e "$f" ]; then echo "$f: missing, and $tc is listed"; fi
      done
    done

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

    declared() {
      awk '{ sub(/\r$/, "") }
           /^derived-work:/ { on = 1; next }
           on && /^[^ #]/ { on = 0 }
           !on || /^ *#/ { next }
           { k = $0; sub(/^[ -]*/, "", k); v = k; sub(/:.*/, "", k)
             sub(/^[^:]*:[ \t]*/, "", v); sub(/[ \t]+#.*$/, "", v); gsub(/["\047]/, "", v) }
           /^ *- / { if (p != "") print p "|" t "|" g "|" s; p = t = g = s = "" }
           k == "path" { p = v } k == "terms" { t = v } k == "tag" { g = v } k == "tagged" { s = v }
           END { if (p != "") print p "|" t "|" g "|" s }' .agentics.yaml
    }
    tags() { sed -n '1,40p' "$1" | tr -d '\r' | sed -n -E 's/^([[:alpha:]]{1,3}[[:space:]]+)?[^[:alnum:]"]*SPDX-License-Identifier: *([^ ]+).*/\2/p' | sort -u; }
    own=$(awk '{ sub(/\r$/, "") } /^  licence:/ { gsub(/"/, ""); print $2; exit }' .agentics.yaml)

    set -f
    declared | while IFS='|' read -r path terms tag tagged; do
      if [ ! -f "$terms" ]; then echo "$path: no terms file at $terms"
      elif ! grep -q -F -- "$tag" "$terms"; then echo "$terms: does not name the tag $tag"; fi
      for pattern in $tagged; do
        git ls-files -co --exclude-standard -- ":(glob)$path/**/$pattern"
      done | sort -u | while read -r f; do
        found=$(tags "$f")
        case "$found" in
          '') echo "$f: no tag" ;;
          "$own" | "$tag") ;;
          *) echo "$f: tagged $(echo $found), and not $own or $tag" ;;
        esac
      done
      # .NET: a package of the component names the terms file as its licence.
      projects=$(git ls-files -co --exclude-standard -- ":(glob)$path/**/*.csproj")
      if [ -n "$projects" ] && ! echo "$projects" | tr '\n' '\0' | xargs -0 grep -l -F PackageLicenseFile > /dev/null; then
        echo "$path: no project names a licence file"
      fi
      # Outside the component: the same kinds of file, read the same way.
      kinds=
      for pattern in $tagged; do kinds="$kinds :(glob)**/$pattern"; done
      git grep --untracked -l -F -e "SPDX-License-Identifier: $tag" -- $kinds ":(exclude)$path" \
        | while read -r f; do
            if tags "$f" | grep -q -x -F -- "$tag"; then echo "$f: tagged $tag, outside $path"; fi
          done
    done
    set +f

It reads every file git does not ignore, tracked or not, and the first 40
lines of each. A file that is written as the project builds and is ignored
is not read here: the test of the tool that writes it holds it, and the
day such files are committed this check reads them with nothing changed.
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
