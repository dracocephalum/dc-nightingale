<!--
  TEMPLATE - copied to the repository root and transformed there into README.md.
  Fill every double-brace placeholder, keep the variant that applies, delete
  every prompt comment as it is answered. Written for people; agents use AGENTS.md.

  Three variants: STANDALONE and MONOREPO for a repository that lists a
  toolchain, by its layout, and DOCUMENTS for one that lists none.

  It stays here afterwards, unchanged, so a layout conversion has the variant
  that was deleted from the generated copy. Every link below is relative to the
  REPOSITORY ROOT, where the output lands - they do not resolve from this
  directory, and that is correct.
-->

# {{REPO_NAME}}

> Initialized with <https://github.com/dracocephalum/dc-agentics>. The
> choices made, and the toolkit commit, are in
> [`.agentics.yaml`](.agentics.yaml); open items are in [`TODO.md`](TODO.md).

{{ONE_LINE_PURPOSE}}

<!-- ==== STANDALONE variant - delete if this is a monorepo, or lists no toolchain ==== -->

## What it is

<!-- Two or three sentences: what this component does, who consumes it, what it depends on. -->

## Run it locally

    dotnet build {{SOLUTION_NAME}}.slnx --nologo -v:q
    dotnet test  {{SOLUTION_NAME}}.slnx

<!-- Anything beyond build and test: configuration to set, a database to start, a URL to open. -->

## Layout

| Path | Purpose |
|---|---|
| `src/` | production code |
| `test/` | tests |
| `agentics/` | the toolkit's rules, templates and scripts — managed by the toolkit and replaced whole by a sync; see `AGENTS.md` |
| `docs/rules/` | this repository's own rules; `AGENTS.md` there is their index |
| `.claude/skills/` | Claude Code shims; the toolkit's are replaced by a sync, a shim of the same name included |

<!-- ==== MONOREPO variant - delete if this is standalone, or lists no toolchain ==== -->

## What is in here

Each category folder holds independent components, one solution each. The
**map of components lives in each category's `README.md`**; this file is the
map of categories.

| Category | What lives there | Map |
|---|---|---|
| `services/` | deployable services | [`services/README.md`](services/README.md) |
| `libraries/` | packages published for others to consume | [`libraries/README.md`](libraries/README.md) |
| `jobs/` | scheduled executables | [`jobs/README.md`](jobs/README.md) |
| `tools/` | internal tooling, never shipped | [`tools/README.md`](tools/README.md) |
| `examples/` | runnable samples of the libraries | [`examples/README.md`](examples/README.md) |
| `infrastructure/` | provisioning | — |
| `ui/` | front-end applications | — |

<!-- Keep only the rows for folders that exist. -->

## Working here

- One solution per component; **no root solution** — build the component you
  are changing.
- Build configuration is inherited from the root by every component.
- Every component has its own `README.md`: what it is, how to run it, how to
  test it.
- `agentics/` and the toolkit's shims under `.claude/skills/` are managed by
  the toolkit and replaced whole by a sync, a shim of the same name included;
  this repository's own rules live in `docs/rules/`.

<!-- ==== DOCUMENTS variant - delete if the repository lists a toolchain ==== -->

## What is kept here

<!-- Two or three sentences: what these documents are for, who reads them, who keeps them current. -->

Documents only: nothing here is built, tested or released.

| Path | Purpose |
|---|---|
| `docs/` | the documents, a folder for each subject once there are several; each folder's `README.md` is its map |
| `docs/rules/` | this repository's own rules for agents; `AGENTS.md` there is their index |
| `agentics/` | the toolkit's rules, templates and scripts — managed by the toolkit and replaced whole by a sync; see `AGENTS.md` |
| `.claude/skills/` | Claude Code shims; the toolkit's are replaced by a sync, a shim of the same name included |

<!-- ==== end variants ==== -->

## Conventions and rules

`AGENTS.md` is the index. The rules under `agentics/rules/` are the toolkit's
standard for how work is done here: code, tests and dependencies where the
repository has them, pull requests, and review. They are for people as much
as for agents, and a sync replaces that folder whole, so an edit there is
lost. The rules this repository adds are under `docs/rules/`, with
their own index there.

## Licence

<!-- Delete this section if the repository has no LICENSE file. -->

{{LICENCE_NAME}} — see [`LICENSE`](LICENSE). Copyright {{YEAR}} {{COPYRIGHT_HOLDER}}.
