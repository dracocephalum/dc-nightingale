# dc-nightingale

A .NET gRPC server and client for the Polecat event-sourcing framework,
following the client pattern of the reference event store.

Toolchain: .NET. Namespace prefix: `Dracocephalum`.

## Repository layout

Each component is a kebab-case folder holding its own `.slnx` — named after its
main project — plus `src/`, `test/` and `README.md`. There is deliberately **no
solution at the repository root**, and no component list here: **each category's
`README.md` is the map** of what it contains, kept current by the new-project
procedure. Read the category map before assuming a component does or does not
exist.

| Path | Purpose |
|---|---|
| `libraries/` | packages published to NuGet |
| `examples/` | end-to-end sample programs that double as integration tests |
| `agentics/` | the toolkit's — `rules/` this repository is held to, see *Agent guidelines* below, and `templates/`; replaced whole by a sync, never edited in place |
| `docs/rules/` | this repository's own rules; `AGENTS.md` there is their index, started from `agentics/templates/rules-AGENTS.md`, and the sync copies its rows into the table below |
| `.claude/skills/` | Claude Code shims; the toolkit's are replaced whole by a sync, a shim of the same name included |

Build configuration lives **once, at the repository root** — `Directory.Build.props`,
`Directory.Build.targets`, `Directory.Packages.props`, `Tests.props`,
`StyleCop.props`, `stylecop.ruleset`, `stylecop.json`, `.editorconfig`. Every
project inherits it. The targets file stamps every assembly's informational
version with the short commit hash (`1.2.3+abcdef12`, `-dirty` when the tree
is not clean); it never fails the build.

Never add a `Directory.Build.props`, `Directory.Build.targets`, or
`Directory.Packages.props` inside a subfolder — a nested copy silently severs
that subtree from everything above, with a green build and no warning.
[`agentics/rules/layout/dotnet.md`](agentics/rules/layout/dotnet.md), *Config lives at the root only*.

## Agent guidelines

Read the linked file **before** acting on a matching request, rather than
working from memory. Each row states *when* it applies; that trigger is what
makes it selectable from a plain-language request.

<!-- agentics:guidelines -->

| When you are | Read |
|---|---|
| Writing, reviewing or refactoring C# in this repository | [`agentics/rules/coding/csharp/csharp-coding-rules.md`](agentics/rules/coding/csharp/csharp-coding-rules.md) — then the file it names where the work is a wait, a name, JSON or gRPC |
| Shaping a boundary — where a type lives, what an assembly may reference, wrapping a generated or third-party API, adding a transport or a backend | [`agentics/rules/coding/architecture.md`](agentics/rules/coding/architecture.md) — language-neutral |
| Writing a comment or a document, or unsure whether something belongs in the code or in a document | [`agentics/rules/coding/where-facts-live.md`](agentics/rules/coding/where-facts-live.md) — one home per fact; language-neutral |
| Naming or changing a tool's commands, options, settings keys, or the files and folders it reads and writes | [`agentics/rules/coding/command-line.md`](agentics/rules/coding/command-line.md) — language-neutral |
| Making a change for speed, judging one that may cost speed, or writing a figure about speed into a document or a change description | [`agentics/rules/coding/measuring-speed.md`](agentics/rules/coding/measuring-speed.md) — language-neutral |
| Touching an entity, a `DbContext`, or a migration | [`agentics/rules/coding/csharp/csharp-ef-core-rules.md`](agentics/rules/coding/csharp/csharp-ef-core-rules.md) |
| Adding a project, component, or test project | [`agentics/rules/coding/csharp/csharp-new-project.md`](agentics/rules/coding/csharp/csharp-new-project.md) |
| Asking where something goes, how it should be named, or what the other layout looks like | [`agentics/rules/layout.md`](agentics/rules/layout.md) — both modes; then the file it names for the toolchain |
| Asking how a solution, a project, a namespace or a test project is named, where build configuration lives, or how the test stack is kept current | [`agentics/rules/layout/dotnet.md`](agentics/rules/layout/dotnet.md) — the .NET half of the layout |
| Starting to build with a toolchain this repository does not list yet | [`agentics/rules/layout.md`](agentics/rules/layout.md), *Adopting a toolchain* |
| Checking a change for secrets, personal data, or local paths, or anything before a first push; or about to name another's product, project, organization or person, or to call one by a role | [`agentics/rules/security-reminders.md`](agentics/rules/security-reminders.md) |
| Adding, upgrading, or replacing a package (any ecosystem) | [`agentics/rules/dependencies.md`](agentics/rules/dependencies.md) |
| Building, committing or publishing what is made from another's code or data, a translation, a port or generated files, where their terms are not a permissive licence | [`agentics/rules/derived-work.md`](agentics/rules/derived-work.md) — settled by the user before anything derived is committed or packed |
| Keeping a copy of another author's programs or tests as they were published, to run them; or changing such work for a run, a seed, a line no compiler takes | [`agentics/rules/saved-copy.md`](agentics/rules/saved-copy.md) — on the user's word for that work; byte for byte, under its own terms; a change that is no correction is a patch kept elsewhere |
| Creating or finding a ticket, or asking which ticket a change is for | [`agentics/rules/change-tracking/change-tracking.md`](agentics/rules/change-tracking/change-tracking.md), then the tracker file it names |
| Starting work on a ticket, naming a branch, publishing the repository, committing, or opening / updating / merging a pull request | [`agentics/rules/source-control/source-control.md`](agentics/rules/source-control/source-control.md), then the host file it names |
| Giving the repository a version, adding or changing a pipeline, publishing a package, changing a version number, or referring to a package built here by a `-ci.` or `-dev` version | [`agentics/rules/delivery/delivery.md`](agentics/rules/delivery/delivery.md), then the toolchain's file and the host file it names — opt-in |
| Adding, naming or starting a check that is not part of the build, benchmarks, a test suite of a standard, a corpus of programs, the tests on another machine; or having a pipeline fetch, or anything publish, a suite of tests or programs that is another's | [`agentics/rules/delivery/checks-on-demand.md`](agentics/rules/delivery/checks-on-demand.md) — a suite that is another's stays on a developer's machine until the repository's owner says otherwise for it |
| Deciding whether repositories belong in an organization of their own, writing an organization's profile or rules, or moving a repository into one or beginning it again there | [`agentics/rules/organization/organization.md`](agentics/rules/organization/organization.md), then the host file it names |
| Reviewing a pull request, a diff, or a set of changes | [`agentics/rules/coding/code-review.md`](agentics/rules/coding/code-review.md) — then the checklist it names for the language of the change |
| Scrubbing, sweeping or auditing this repository for drift or inconsistency — or after any move, rename or restructure | [`agentics/rules/scrub.md`](agentics/rules/scrub.md) |
| Measuring what this repository's documents cost an agent to read, or compacting them | [`agentics/rules/optimize.md`](agentics/rules/optimize.md) — measures unless asked for more |
| Bringing this repository up to a newer version of the toolkit it was initialized with | the toolkit's own `repo/upgrade.md`, operation 2, run from a checkout of dc-agentics; `.agentics.yaml` records the commit this repository came from |
| Finding what exists — which component does what, where something lives | `README.md` here; in a monorepo each category's `README.md` maps its components, and each component's says how to run it |
| Understanding how the pieces fit, or why the code is shaped the way it is | `DESIGN.md` at the root, once it is written — the seams and the reasons; *Root documents* in [`agentics/rules/layout.md`](agentics/rules/layout.md) |
| Starting any source-control action, or asked what this repository's settings and defaults are | [`.agentics.yaml`](.agentics.yaml) — the mode the agent works in (`auto`, `local`, `manual`) and every choice made at initialization |
| Leaving something unfinished, blocked, or undecided — or asked what is still open | [`TODO.md`](TODO.md) — add it there; a remark in a conversation is lost |
| Upgrading the event store's packages: Polecat, Marten, and the JasperFx and Weasel packages they bring | [`docs/rules/store-upgrades.md`](docs/rules/store-upgrades.md) |

The documents above are the substance, for every tool. In Claude Code some
are also invocable through a shim in `.claude/skills/` — `/new`, `/review`,
`/change-tracking`, `/scrub`, `/optimize`, `/upgrade`, `/source-control`,
`/checks` — or
just ask in plain language; each follows the same document. `/review` is the
rules pass and the built-in `/code-review` the bug-hunting pass, and the two
complement each other. `/scrub` is neither: it looks for drift and
inconsistency, and reports rather than fixing.

This block is generated, and a sync rewrites it: the toolkit's rows, then the
rows of every index the `rules.local` folders in `.agentics.yaml` hold
(`docs/rules/AGENTS.md`). A rule of this repository's own is a file under
`docs/rules/` and a row in that index, never a row typed here. Everything
outside the block is this repository's: a row that only points at one of its
own documents, with no rule behind it, goes in a second table right after
the block. A local rule that disagrees with a toolkit rule has no referee:
replace by excluding, amend by saying so in the document — *Precedence* in
[`agentics/rules/layout.md`](agentics/rules/layout.md).

### A question is answered before anything is changed

- **A message that asks** (what do you think, is there a way, would it,
  should we, why) **gets an answer and a recommendation, and no change**: no
  edit, commit, push or ticket. Reading, and a check that changes nothing,
  are fine where the answer needs them.
- **The change starts on a go-ahead**, or where the message itself
  instructs.
- **A message that asks and instructs: the answer comes first, as text,
  before the first change.** Where the answer could alter the work asked
  for, stop there and wait.
- **Unsure which it is: a question.** A round trip costs a minute; a wrong
  change costs the run and its undoing.

<!-- /agentics:guidelines -->

## This repository's own documents

The root documents the toolkit's table does not know, in its columns; they
sit outside the generated block, where a sync never reaches, because they are
documents of the repository and not rules.

| When you are | Read |
|---|---|
| Naming a concept, or unsure what a term means here | [`GLOSSARY.md`](GLOSSARY.md) — use its word; add a term there when a new one settles |
| Making the API behave differently from the reference event store on purpose, or asked why it differs | [`VARIANCES.md`](VARIANCES.md) — record the difference and the reason there |
| Deferring a product feature with its approach already decided | [`PLANNED.md`](PLANNED.md) — record it there; `TODO.md` is for what is owed soon |
| Noting something that might be worth doing, with nobody having decided it belongs to the product | [`IDEAS.md`](IDEAS.md) — the thought and what would settle it; it moves to `PLANNED.md` when taken up |
| Deciding not to build something someone may want, or asked whether the gateway does it | [`UNSUPPORTED.md`](UNSUPPORTED.md) — record why not and what would make it worth doing; it moves to `PLANNED.md` when wanted |
| Working around a limit of the store, or wanting something only its maintainers can change | [`UPSTREAM.md`](UPSTREAM.md) — record the request and the workaround there; it becomes a `TODO.md` entry only while it blocks |

## Conventions

| Thing | Convention | Example |
|---|---|---|
| Directories | lowercase, hyphenated | `proxy-gateway` |
| Projects, assemblies, namespaces | PascalCase, prefixed | `Dracocephalum.ProxyGateway` |
| Test projects | `test/<Project>.Tests/` mirrors `src/<Project>/` | `Dracocephalum.ProxyGateway.Tests` |

A trailing `.Core` names the assembly, not the namespace — `Dracocephalum.Core` has
namespace `Dracocephalum` — applied by `Directory.Build.props`; the full rule and
its edge cases are in [`agentics/rules/layout/dotnet.md`](agentics/rules/layout/dotnet.md).

## Code intelligence — use what is connected, fall back when it is not

Two optional tools answer questions about symbols instead of text. Which are
there depends on the machine and shows in the session's own tool list; neither
is required, and neither is recorded in `.agentics.yaml`.

- **The `LSP` tool** (Claude Code, with a language-server plugin). Reads only:
  definitions, references, implementations, symbols, and diagnostics after an
  edit. **Connected:** prefer it over grep for "where is this used" and "what
  implements this". A first call that fails with `server is starting` is
  called again; the server loads on the first question, and searches the
  session's working directory of that moment. Be at the repository root
  then: from a folder of several repositories it loads the largest solution
  of any of them.

  **Several solutions:** the C# server holds one — the one listing the most
  projects — and answers for that one only, without saying so. A local
  solution of every project makes it hold them all. Write it before the first
  question of a session and again after adding a project; it is ignored by
  git, never built, and safe to rewrite at any time:

      mkdir -p .lsp && { echo '<Solution>'; git ls-files -co --exclude-standard '*.csproj' | sed 's|.*|  <Project Path="../&" />|'; echo '</Solution>'; } > .lsp/All.slnx

  A type the workspace symbol search does not find is in a project the server
  does not hold; references are then confirmed with Serena or a text search.
- **[Serena](https://github.com/oraios/serena)**, for which this repository
  carries a project file (`.serena/project.yml`). Reads the same and also
  edits by symbol. **Connected:** call `initial_instructions` once per coding
  task. Use it for `rename_symbol`, `replace_symbol_body` /
  `insert_after_symbol` and `safe_delete_symbol` — one method body instead of
  a 400-line file — and for navigation when the `LSP` tool is absent
  (`get_symbols_overview`, `find_symbol`, `find_referencing_symbols`). A
  rename leaves what is only named after the symbol, test method names for
  one; search for those after it.
- **Neither connected:** use the ordinary tools; do not stop, install, or ask
  about it mid-task.

Both read the solution's projects — `dotnet restore` first if references look
incomplete.

## Building and testing

    dotnet build <solution> --nologo -v:q
    dotnet test  <solution>

**If the build fails only on spacing rules** — `SA1009`, `SA1011`, `SA1111`,
`SA1028`, `SA1518` — do not fix them by hand:

    dotnet format analyzers <solution>

corrects every one at once; rebuild. Run the same command once before a
pull request is opened, and again before its last push if C# changed in
between. It is a repair and a step of the pull request, not of every commit
or every build: the build fails on the same rules, so a commit that builds
is already clean of them, and the pass is slow. It was measured at a minute
on a solution that builds in eight seconds, and `--include` does not make
it cheaper.

**Keep build output out of context.** Build with `--nologo -v:q` and grep for
`error|warning`. Test output is already terse, so grep it for
`total:|failed:|error` and report those lines, never a full log. **Never pass
`--nologo` to `dotnet test`**: the platform's test host rejects it, and not
with a message about the flag - it reports `Zero tests ran` and exit code 5,
which reads as a flake and is not one.

**Warnings are errors.** StyleCop rules set to `Warning` fail the build; rules
at `Info` never surface at build time and appear only in the editor.

A `*.Tests` project inherits the whole test stack from `Tests.props`, so its
`.csproj` holds only `TargetFramework` and a `ProjectReference` —
[`agentics/rules/coding/csharp/csharp-unit-tests-rules.md`](agentics/rules/coding/csharp/csharp-unit-tests-rules.md).
It holds unit tests only. A `*.Tests.Integration` project holds tests that
need a live dependency; a plain `dotnet test` builds it and runs none of it —
pass `-p:RunIntegrationTests=true` to run them.

Do not report work as complete until `dotnet build` and `dotnet test` both pass,
with the test count you expect: zero tests and a green exit is a misconfigured
runner, not success.
