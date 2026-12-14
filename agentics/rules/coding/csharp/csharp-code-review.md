# C# code review checklist

Applies after the general pass in [`../code-review.md`](../code-review.md).
Every item here is something the build **cannot** catch — StyleCop, analyzers
and warnings-as-errors already reject formatting, naming style, and the
banned-API list. The authority for each item is
[`csharp-coding-rules.md`](csharp-coding-rules.md) and the files its
sections name,
[`csharp-ef-core-rules.md`](csharp-ef-core-rules.md), and
[`csharp-unit-tests-rules.md`](csharp-unit-tests-rules.md); cite the rule.

| Smell in the diff | Rule | Label |
|---|---|---|
| PII, token, or payload in a log, metric, or span | Observability | `issue (blocking)` |
| `LogInformation` on a hot path, or as the default level | Observability | `issue` |
| `userId`, `sessionId`, request id as a metric tag | Observability | `issue` |
| New `DateTime` property, parameter, or return | Time | `issue` |
| `new DateTimeOffset(dateTime)` on a value of unknown `Kind` | Time | `issue (blocking)` — silently assumes local |
| A timeout added to make a hang visible, with no reason of its own | Waits, delays and timeouts | `issue` |
| An awaited call to a database, a network service or another process with no time to give up in, where an overload offers one | Waits, delays and timeouts | `issue` |
| A timeout around each read of a stream to tell a quiet peer from a dead one; a heartbeat with no stated reason | Waits, delays and timeouts | `suggestion` |
| A background loop that can end without failing its waiters; a cancellation caught as "stopping" that its own token did not ask for | Waits, delays and timeouts | `issue (blocking)` |
| A long duration as a literal at its call site, or two dependent durations as separate constants | Waits, delays and timeouts | `suggestion` |
| `DateTime.Now` / `UtcNow` in production code — the build should have caught it; if it did not, `BannedSymbols.txt` is not attached | Time | `issue` |
| `async` method without a `CancellationToken`, or one that drops it | Types and APIs | `issue` |
| `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` | Types and APIs | `issue (blocking)` |
| Public API returning `List<T>` or `T[]` | Types and APIs | `suggestion` |
| Small in-memory list wrapped in `IAsyncEnumerable<T>` | Types and APIs | `suggestion` |
| Implicit conversion operator on an id or value object | Types and APIs | `issue` |
| AutoMapper / reflection mapper introduced | Types and APIs | `issue (blocking)` |
| A static helper whose first parameter is its subject and that uses nothing else of its class, not written as an extension; or an extension that is a factory, needs state, or has no one subject | Types and APIs | `suggestion` |
| An extension that is `public` with no caller outside, sits in a namespace enclosing other features, extends `object`, or has a bare name on a primitive or `string` | Types and APIs | `issue` |
| A static class named `Extensions`, `Helpers` or `Utils` | Types and APIs | `suggestion` |
| `!` to silence a nullable warning | Types and APIs | `issue` |
| `throw new Exception(...)` or `catch (Exception)` swallowing | Design | `issue` |
| `JsonSerializer` called without the repository's options, or `new JsonSerializerOptions` outside the one class that defines them | Conventions, JSON | `issue` |
| Validation or not-found expressed as a throw where the component uses result records | Design | `suggestion` |
| Entity or `DbSet` type crossing the API boundary | Design | `issue` |
| Enum property without `.HasConversion<string>().HasMaxLength(…)` | EF Core, Model | `issue` |
| New `DbContext` without a `ModelConventions.Check` test, or the check loosened to let a violation pass | EF Core, Model | `issue (blocking)` |
| Context over tables another tool owns without the test that compares its model with the owner's definitions, or with migrations of its own | EF Core, *A schema another tool owns* | `issue (blocking)` |
| Query in a loop; `Include` or a projection missing where a navigation is read | EF Core, *Queries* | `issue` |
| `DateTimeOffset` with non-zero offset saved on PostgreSQL | EF Core | `issue (blocking)` |
| `decimal` property named like a money amount without `HasPrecision(19, 4)` | EF Core, Model | `issue` |
| `DeleteBehavior.Cascade` or `ClientCascade`; `ON UPDATE CASCADE` in a migration | EF Core, Model | `issue (blocking)` |
| Composite or non-`Guid` primary key, or a key column not named `Id` | EF Core, Model | `issue` |
| Plural table name; `HasDefaultSchema` missing or the schema not confirmed | EF Core, Model | `issue` |
| A mapped table with no `DbSet`, or a `DbSet` not named for its entity (the class name or its plural) | EF Core, Model | `issue` |
| A context, its entities or its migrations outside `Data`; migrations at the project root instead of `Data/Migrations` | EF Core, *Where it lives* | `suggestion` |
| Column referring to another table not named `<Table>Id`; reference to one of the context's own tables without a foreign key; a foreign key added to a table the context does not own | EF Core, Model | `issue` |
| Migration with `DropColumn`, `DropTable`, `RenameColumn`, or a narrowing `AlterColumn` | EF Core, Migrations | `issue (blocking)` — breaks the release still running |
| `AddColumn` with `nullable: false` or `defaultValue:` on an existing table | EF Core, Migrations | `issue (blocking)` |
| `CreateIndex` on an existing table without the online option and a confirmed row count | EF Core, Migrations | `issue` |
| Index change generated as `DropIndex` + `CreateIndex` | EF Core, Migrations | `issue` — `DROP_EXISTING` or create-then-drop |
| Migration or `ModelSnapshot` edited by hand; real connection string in a design-time factory | EF Core, Migrations | `issue (blocking)` |
| `Database.Migrate()` at startup in a service that can run more than one instance | EF Core, Migrations | `issue` |
| A setting's default changed in its options class and not in the component's README row, or the other way | [`../where-facts-live.md`](../where-facts-live.md) | `issue` |
| Scoped service injected into a singleton (captive dependency) | Design, *A service lives no shorter than what it holds* | `issue (blocking)` |
| `IDisposable` created and not disposed / not `await using` | Design, *What you create, you dispose* | `issue` |
| A well-known pattern worn in part: a disposed object given out again, `Equals` or `==` on instances that cannot stand in for each other, an `Open` whose forgotten `Close` leaves the program wrong, with nothing to dispose | Design | `issue` |
| A class written for dependency injection with two public constructors, its options not first, a concrete collaborator where an interface exists, or an optional parameter with no reason beside it | Design | `suggestion` |
| In a library: a `public` member with no caller outside, an interface wider than its consumer calls, a consumer calling `protected` or `internal` members | Design | `suggestion` |
| A component's several exceptions with no base of their own; misuse by the caller thrown as one of them | Design | `suggestion` |
| A parameter a caller could leave out ahead of one the call cannot be read without, a collaborator ahead of the one it is built on, or an order that differs from a sibling's | Types and APIs | `suggestion` |
| A new class bound from configuration, or holding a command line's parsed values, and not named `XOptions`; never one that was already there or has a `...Settings` base | Conventions, Configuration | `nitpick` |
| Pattern (Strategy, Factory, Mediator) with one implementation | Design | `question` |
| MediatR added | Design | `issue (blocking)` — ConduitR |
| Workaround, ordering constraint, lock, or arbitrary-looking literal with no comment saying why | Comments | `issue` |
| Comment that contradicts the code beside it | Comments | `issue` — a stale claim misleads with authority |
| Public type or member without a `<summary>`, or one that only restates the name | Comments | `issue` |
| Comment narrating what the code plainly does | Comments | `nitpick` — improve the name instead |
| Method named for the noun it returns (`LeaseName(id)`, `OptionsFor(x)`), or a delegate-typed member named as a verb; not a result/error factory under a class that supplies the verb | Naming | `suggestion` |
| gRPC service implementation not named for its proto service plus `Service` (`TenantsService : Tenants.TenantsBase`), or a wire package referenced by the domain assembly rather than its `Protocols.<Stack>` sibling | gRPC contracts | `suggestion` |
| A type named for its purpose where a term of art fits (`WorkingMemory` for an arena), a plural on one object, a name the platform already uses for something else (`WorkingSet`, `Frame`), one concept under several words, a generic word (`Level`, `Mode`, `Data`, `Info`) left unscoped, or a member named for a concept its type does not show (`HasSameIdentityAs` with no `Identity`) | Naming, *Choosing a name* 1 | `suggestion` |
| A property shortened to its type's generic last word beside a sibling it shares (`context.Memory` beside an arena), or renamed only to avoid its type's name | Naming, *Choosing a name* 1 | `suggestion` |
| One member of a domain's vocabulary renamed alone to please an analyzer, or the warning suppressed wider than the set | Naming, *Choosing a name* 1 | `suggestion` |
| A bool whose first word does not say who answers, a state name on an instruction (`IsOnStack` meaning "take from the stack"), a verb-or-noun word standing alone (`ListOnly`), or a second bool for a third answer | Naming, *Choosing a name* 2 | `suggestion` |
| An enum whose zero value is not safe to get by accident, or a `[Flags]` enum whose zero is not `None` | Naming, *Choosing a name* 2 | `issue` |
| A qualifier with no counterpart (`New`, `Temp`, `Real`), or a relative one (`Own`, `Other`) on a name that is shared, imported or passed on | Naming, *Choosing a name* 3 | `suggestion` |
| Derived names with two conventions for one role, a numbered or vague part (`Process2`, `ProcessImpl`), or an affix of our own where the platform has one (`XCore`, `XAsync`, `TryX`) | Naming, *Choosing a name* 4 | `suggestion` |
| A rename that leaves a use, a file name or, before a first release, an alias behind | Naming, *Choosing a name* 5 | `suggestion` |
| Commented-out code, change history, author tag, or task narration ("added per request") | Comments | `issue` |

Tests:

| Smell | Rule | Label |
|---|---|---|
| `A.Fake<T>()` without `.Strict()` | Strict fakes | `issue` |
| Asserting on an AutoFixture value that was never set | Assert only what you set | `issue` |
| `Thread.Sleep`, `Task.Delay`, real clock | Independent and deterministic | `issue (blocking)` |
| A test that waits out a production duration, or one on shortened time never shown to fail without the fix | A long wait is shortened, and the test still reproduces | `issue` |
| Test name not `Method_WhenCondition_ShouldResult` (or the Given form) | Naming | `nitpick` |
| No `// Arrange` / `// Act` / `// Assert` | `// Arrange`, `// Act`, `// Assert` | `nitpick` |
| Private method tested via reflection | Public behaviour only | `issue` |
| Second test for the same behaviour | No duplicates | `suggestion` |
| Test project with its own `PackageReference`s | `Tests.props` | `issue` |

Project and packages:

| Smell | Rule | Label |
|---|---|---|
| `Version="…"` on a `PackageReference` | central package management | `issue (blocking)` — fails restore |
| New package not in `allowed-licenses.json` tiers | [`dependencies.md`](../../dependencies.md) | `issue (blocking)` until reviewed |
| Package added without `nuget-license -t` passing on the whole graph | [`dependencies.md`](../../dependencies.md) | `issue (blocking)` |
| A `LicenseRef-` override or allow-list entry without its record in `license-exceptions.json` and its text under `licenses/` | [`dependencies.md`](../../dependencies.md) | `issue (blocking)` |
| `Directory.Build.props` or `Directory.Packages.props` below the root | layout | `issue (blocking)` — severs the subtree |
| `.csproj` in `services/`, `jobs/`, `tools/`, `examples/` without `IsPackable=false`, other than a service library, which is packable on purpose ([`csharp-new-project.md`](csharp-new-project.md)) | layout | `todo` |
| A root-level solution in a monorepo | layout | `issue` |
