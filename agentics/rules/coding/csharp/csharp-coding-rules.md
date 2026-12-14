# C# coding rules

Apply to every C# project in this repository, tests included.

Formatting is enforced by the build — root `.editorconfig`, `stylecop.ruleset`,
warnings as errors — so it is not repeated here. This file covers what the
build cannot check.

Six subjects have a file of their own, named in its section below and read
only when the work touches it: waits and timeouts, choosing a name, EF Core,
JSON, gRPC and unit tests.

## Observability

**Never emit PII, secrets, tokens, or payloads** in logs, metrics, or spans.
No exceptions.

Logging:

- Structured only: `ILogger` message templates with named placeholders. Never
  interpolated or concatenated strings.
- Production minimum level is **Warning**. `Information` is enabled only for
  specific classes or namespaces through configuration overrides — never as the
  default.
- Before adding a log line confirm it helps on-call or operations, is not
  already covered by a metric or span, is off the hot path, and carries no
  sensitive data. If unsure, leave it out.

Metrics and spans:

- No high-cardinality tags. Never `userId`, `sessionId`, `batchId`, `jobId`,
  request ids, or any unbounded value.
- Span attributes are few, stable, and non-PII.

## Design

- **Secure by default.** Least privilege, safe defaults, validate at boundaries.
- **Resilient.** A call that can block on something outside the process is
  given a time to give up in; see *Waits, delays and timeouts* below. Retries
  only for idempotent operations. Explicit fallbacks.
- **Fails fast.** A failure reaches whoever is waiting on its result, with its
  cause; see *Waits, delays and timeouts* below.
- **Testable.** Retry, polling, and time-dependent logic take a `TimeProvider`
  and overridable timeouts, so tests never wait on real time; the same
  section says how.
- **Extensible without speculation.** Extract shared behaviour on the third
  concrete use — not "just in case". Prefer composition and constructor
  injection. Keep abstractions small and domain-shaped.
- **A class written for dependency injection, a service made once that
  holds what it works with, has one public constructor: its options first,
  each collaborator by its interface where it has one, no optional
  parameter.** Least of all one that makes a collaborator where none is
  given: two objects meant to share one then each get their own. A
  parameter most callers cannot give and no settings file can hold, a
  table of delegates, may be optional: last, with its reason in its
  `<param>`. A class made for each use around what its caller already has,
  a file over a stream, follows the platform's habits instead,
  `leaveOpen = false` among them.
- **A service lives no shorter than what it holds.** A singleton or a
  hosted service never takes a scoped service, a `DbContext` among them, in
  its constructor: it would hold one instance for its whole life, shared by
  every caller. It takes a factory, `IDbContextFactory<T>` or
  `IServiceScopeFactory`, and makes one for each unit of work. The host's
  scope validation stays on, so that it refuses the mistake it can see at
  start.
- **What you create, you dispose; what you are given, you do not.** `await
  using` where the type is `IAsyncDisposable`, `using` otherwise, on the
  line that creates it, so that every path out disposes it. A dependency
  from the container is the container's to dispose. Where ownership passes
  on, from a factory method to its caller say, the name or the `<returns>`
  says so.
- Apply a pattern (Strategy, Factory, Decorator, Mediator) only when it buys
  clarity, testability, or extensibility. Simplest solution first.
- **A well-known pattern is applied whole or not at all.** Readers, tools
  and collections act on all it promises: of `IDisposable`, that `Dispose`
  is final; of `Equals`, `IEquatable<T>` and `==`, that either value may
  stand in for the other. A type that cannot keep one of them:
  - **puts the pattern on a thin object that can, over the one that
    cannot**: a connection that is disposed over a physical one that is
    pooled, never a disposed object given out again;
  - **or takes the names of a pattern that fits**, and says why: `Rent`
    and `Return`; `IsEquivalentTo(other)` for a comparison looser than
    equality.

  Changing a design so that a pattern fits may cost speed, and that cost
  is measured, [`../measuring-speed.md`](../measuring-speed.md). Where a
  call the caller forgets leaves the program wrong, an `Open` with no
  `Close`, the design is changed to a pattern that cannot be forgotten,
  unless the measurement shows it costs too much.
- **Mediator via a library means ConduitR** (`ConduitR` +
  `ConduitR.DependencyInjection`; `ConduitR.Validation.FluentValidation` when
  validating). MIT-licensed. **Not MediatR**, which is commercially licensed
  from v13. The abstractions match MediatR's by name — `IRequest<T>`,
  `IRequestHandler<,>`, `INotification`, `IPipelineBehavior<,>` — but
  registration is `AddConduit(...)` and optional features are separate
  packages, so treat a migration as a port, not a package swap.
- **A library's public surface is the least its callers need**: a public
  member is a promise to every later version. A type starts `internal` and
  is made `public` for a caller that exists. What a consumer may replace is
  an interface of the calls it makes, often one method, and the class that
  ships keeps the rest. The surface leaks where the consumer calls
  `protected` or `internal` members, or is handed pieces it only hands
  back. The whole is reviewed before the first release without a label,
  [`../../delivery/delivery.md`](../../delivery/delivery.md).
- **Never expose the persistence schema.** Queries return DTOs or projections;
  entities stay behind the boundary.
- **The core knows no transport and no storage.** Where a type lives, what
  an assembly may reference, how a generated or third-party type is kept off
  the core's surface, and what crosses a seam (copy, view or stream) are in
  [`../architecture.md`](../architecture.md); the C#-specific spellings are
  *Naming* and *gRPC contracts* here.
- **Expected failures are values or well-known exceptions; unexpected ones are
  exceptions.** Validation, not-found, conflict, business-rule rejections: either
  return a domain-specific result record carrying an error code, or throw a
  well-known domain exception that the pipeline translates — in ASP.NET Core, an
  `IExceptionHandler` producing `ProblemDetails`. Pick one style per component
  and keep to it. Everything else throws a specific domain type such as
  `ServerConnectionTimeoutException`, never bare `Exception`. The exceptions
  of one component share an abstract base named for it, as `DbException` is
  for every database provider: it says where to look and is caught as one.
  Not where no caller would catch two of them together. Misuse by the
  caller stays the platform's: `ArgumentException`,
  `ObjectDisposedException`.

## Waits, delays and timeouts

Before writing a wait, a delay, a retry, a poll, a timeout, a background
loop, or the reader of a stream or a subscription, follow
[csharp-waits-and-timeouts.md](csharp-waits-and-timeouts.md).

## Naming

- **`_camelCase` for private and internal fields**, PascalCase for everything
  a type exposes, camelCase for locals and parameters — the `dotnet/runtime`
  convention. The underscore is what makes a field recognizable at the point
  of use, which is why **`this.` is not written**: a parameter `value` cannot
  collide with a property `Value`, a field is already marked, and the compiler
  catches the rest. `stylecop.ruleset` has both rules off on purpose and says
  what turning either on would cost.
- **Acronyms: a two-letter acronym keeps both capitals** (`IOControl`,
  `UIElement`); **a longer one is cased as a word** (`XmlReader`,
  `HtmlParser`); **an abbreviation is a word** (`Id`, `Ok`, `Db`). The
  difference is what was shortened: an acronym takes the initials of several
  words, input/output, and an abbreviation shortens one, database, so it is
  `DbContext` and never `DBContext`. In camelCase the leading one is all
  lower case: `ioControl`, `xmlReader`, `dbContext`.
- **A method name opens with a verb, or with `To`, `From`, `Is`, `Has`,
  `Can`, `Should` or `Try`; never with the noun it returns.**
  `GetLeaseName(id)`, `ToInfo(summary)`, `ParseIds(text)`,
  `RequireGroupName(name)`, not `LeaseName(id)`, `Info(summary)`,
  `Ids(text)`, `GroupName(name)`, and not the suffix forms `OrdinalOf`,
  `OptionsFor`, `OwnerAt` either. A delegate-typed parameter, field or
  property is a role noun: `callback`, `factory`, `keySelector`, `keeper`.
  That split is what keeps `Foo(x)` readable: a verb is a method being
  called, a noun is a stored delegate being invoked. No analyzer checks it;
  review does. Three shapes are allowed as they are: factories of results or
  errors under a class that supplies the verb (`Results.NotFound()`,
  `Errors.GroupNotFound(stream, group)`), test-data builders in test
  projects (`Record(stream, 3)`, `Event("paid")`), and the accessor a
  `[GeneratedRegex]` generates, named for its pattern with a `Regex` suffix
  as the BCL samples do (`CollationNameRegex()`).

### Choosing a name

The rules above say how a name is spelled; five more say which name:

1. Name a thing for what it is, by its term of art.
2. Name a value for the question its reader asks of it.
3. Qualify a noun only where it has more than one reading, with the word
   that says which.
4. A name derived from another adds one affix per role, the same
   everywhere.
5. A rename covers every use in the same change.

Each is defined, with its tests and examples, in
[csharp-choosing-names.md](csharp-choosing-names.md), and these are only
its headings. Follow it before the name of a type, a public or shared
member, an enum, a bool or a setting is settled, and before one is renamed.
It also holds what the five do not say: the first word of a bool, the zero
value of an enum, a word that is both verb and noun, and a vocabulary taken
from a domain.

## One type per file, and the feature file

**One top-level type per file, named for it.** `SA1402` and `SA1649` enforce
both halves, so the name on disk is the name in code and nothing ever needs a
search. That is deterministic organization, and it is worth more to an agent
than to a person: a file is found by the type it is asked about.

The pattern that seems to fight it is CQRS — a request, its handler, its
result, and often its validator belong together, and splitting them across
four files is what makes a feature hard to hold in one read. They stay
together **as nested types under one static class named for the feature**,
which satisfies the rule because nested types are not counted:

    public static class GetTodayWeather
    {
        public sealed record Query(CityId City);
        public sealed record Result(Temperature Now, Forecast Next);
        public sealed class Validator : AbstractValidator<Query> { ... }
        public sealed class Handler(IWeatherSource source) : IRequestHandler<Query, Result> { ... }
    }

- **The outer class is a verb phrase**: `GetTodayWeather`, `SetLocation`,
  `CancelOrder`. It is the file name, and it is what the feature is called
  everywhere — in a ticket, a pull-request title, a log line.
- **The nested names are fixed**: `Query` for a read, `Command` for a write,
  then `Result`, `Handler`, and `Validator` when there is one. Never
  `GetTodayWeatherQuery` inside `GetTodayWeather`; the outer name already says
  it, and `GetTodayWeather.Query` reads as a sentence.
- **Request and result are records**, per *Types and APIs*. The handler is a
  sealed class and takes its dependencies through the primary constructor.
- Registration by assembly scanning finds nested types; nothing extra is
  needed for ConduitR to see them.

The second case is a settings tree: an options class owns the types of its
sub-sections as nested classes — *Configuration*, below.

## Types and APIs

- **Records for DTOs, messages, and events.** `init`, not `set`.
- **Typed IDs and value objects are `readonly record struct`.** Validate in
  the constructor and trust the value everywhere after. **No implicit conversion
  operators** — a `UserId` must never silently accept a `Guid`; convert
  explicitly at the boundary.
- **Accept the narrowest collection abstraction** — `IEnumerable<T>` to iterate,
  `IReadOnlyList<T>` to index. **Never return `List<T>` or `T[]` from a public
  API**; return `IReadOnlyList<T>` or `IReadOnlyCollection<T>`.
- **Stream with `IAsyncEnumerable<T>`** whenever the producer is genuinely
  streaming — unbounded, paged, or I/O-driven. Mark the producer's token
  `[EnumeratorCancellation]` and consume with `.WithCancellation(token)`.
  Bounded results materialize to `IReadOnlyList<T>`; never wrap a small
  in-memory list in `IAsyncEnumerable<T>`.
- **Map explicitly.** Extension methods such as `entity.ToDto()`. No
  reflection-based mappers.
- **Parameters run from what the call cannot be read without to what a
  caller could leave out.** First what the method would be split on were
  it several, a constructor's options among them: `Rent(usage, bytes)`
  would be `RentForState(bytes)`, never `Rent16(usage)`. Then what it acts
  on; then quantities and positions; then what has a default; then the
  platform's tail, `out`, `params`, `CancellationToken`. An extension's
  `this` parameter stands before all of them.
  - **Peers go by which is built on which**, `(heap, store)`,
    `(connection, transaction)`: the order a caller makes them in. Failing
    that, the one shared more or living longer first; failing that, one
    order kept wherever the two meet, never the alphabet, which a rename
    reorders.
  - **A family of methods keeps one order, and the platform's order for a
    shape stands**: `(array, index, length)`, `(source, destination)`.
- **A helper that works on one value is an extension on it.** The test: its
  first parameter is what it works on, and it uses nothing else of the class
  it sits in — a mapping, a query filter, a value read off one object. Not a
  factory, not a method with several collaborators and no subject, not one
  that needs state.
  - **A type of ours takes a member instead**, unless the knowledge belongs
    to another layer than the type's: what the wire or a table calls a thing
    is not the domain type's to know.
  - **`internal`, in the namespace of the code that uses it.** A file sees
    every namespace enclosing its own without a `using`, so an extension
    declared high is on every value of that type below it. A `public` one is
    part of the surface, written because a caller outside needs it.
  - **Any type, primitives and `string` included, never `object`.** There
    the name carries the domain — `IsInvoiceNumber`, not `IsValid` — because
    a member the type gains later wins over an extension of the same name,
    silently.
  - **The class is named for the subject or the role** —
    `InvoiceExtensions`, `InvoiceWireExtensions` — never `Extensions`,
    `Helpers` or `Utils`, and sits beside the code that uses it.
  - **An `extension(T value)` block** (C# 14) where a property reads better
    than a method, or several members share a receiver.
- **Every `async` method takes a `CancellationToken`** and passes it on.
  **Never block on a task** — no `.Result`, `.Wait()`, or
  `.GetAwaiter().GetResult()`. `ConfigureAwait(false)` in a library only, a
  project others reference, which cannot know whose context it runs on; never
  where the code after the `await` needs the caller's context, a UI or a
  single-threaded host, library or not.
- **Never `!` a nullable warning away.** Fix the flow or make the type nullable.

## Time

- **`DateTimeOffset`, never `DateTime`.** No new `DateTime` properties, fields,
  parameters, or return types. Where a `DateTime` arrives — framework APIs,
  legacy code, a database — convert at that boundary and pass on a
  `DateTimeOffset`.
- **Conversion depends on `Kind`, and `Unspecified` is a stop.**
  `Utc` → `new DateTimeOffset(value, TimeSpan.Zero)`. `Local` →
  `new DateTimeOffset(value)`. `Unspecified` → the offset is unknowable:
  **ask the user** which zone the value is in. Never let
  `new DateTimeOffset(unspecified)` run — it silently assumes local time.
- **In production code, "now" is `TimeProvider.GetUtcNow()`.** Never
  `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, or
  `DateTimeOffset.UtcNow` there — the testability rule already requires the
  `TimeProvider`. Tests may use `DateTimeOffset.UtcNow` for arbitrary
  timestamps in test data; anything the system under test *reads* still goes
  through `FakeTimeProvider`. Enforced at build time by `BannedSymbols.txt`
  (`RS0030`) in non-test projects.

## Entity Framework Core

For entities, `DbContext` configuration, and migrations — enum storage,
`DateTimeOffset` on PostgreSQL, and the migration safety rules — follow
[csharp-ef-core-rules.md](csharp-ef-core-rules.md).

## Comments

Comments are for the next reader, who is a person — a maintainer, a reviewer,
the author a year on. Write prose: full sentences, plain words, as the design
would be explained across a desk. The measure is cognitive load: the reader
should not have to reconstruct the reasoning from the code, or open three
other files to learn why this one exists.

- **Why, not what.** The code says what. The comment says why this way,
  where the reason is local to the line or the type: the requirement, the
  constraint, the trade-off, the alternative rejected. A choice across types
  is `DESIGN.md`'s, and the type's comment names its seam in a line
  ([`../where-facts-live.md`](../where-facts-live.md)).
  `// increment the counter` is noise; `// Counted before the write, so a
  crash between the two over-reports rather than under-reports; the
  reconciler tolerates that direction.` is a comment.
- **Every non-trivial type opens with its role**, in its `<summary>`: what it
  is, what it is for, what calls it, what it relies on, what it must never do — enough to
  decide without reading the body.
- **Rationale sits where the question arises.** A surprising line, a
  workaround, an ordering that matters, a lock, an arbitrary-looking literal:
  the comment goes directly above it. Link the ticket, spec, or vendor page
  when one exists; a link stays authoritative where a paraphrase drifts.
- **State invariants the type system does not enforce.** "Callers hold the
  lock", "sorted by time, oldest first", "never called concurrently".
- **A comment is a claim the code must keep true.** Change it in the same
  commit, or delete it; a stale comment misleads with authority, and
  reviewers read each one against the code beside it.
- **If a comment explains what the code does, fix the code first** — a better
  name, an extracted method — and comment what remains.
- **Nothing source control holds, nothing about the authoring session.** No
  commented-out code, change history, or author tags; no "added per request"
  or restatement of the rule that prompted the change. The reader was not in
  the conversation.
- **XML doc comments on every public API**, and they are the contract, not
  the design: `<summary>` in one to three sentences; `<remarks>` for what a
  caller needs beyond it and nothing else says, an ordering, a thread-safety
  promise, a failure; `<example>`/`<code>` where a usage example clarifies.
  Never the algorithm, which is said in the body beside the lines that do it,
  and never the reason the system is built this way, which is `DESIGN.md`'s
  and is pointed at ([`../where-facts-live.md`](../where-facts-live.md)).
  The build emits `$(AssemblyName).xml` beside each
  non-test assembly for IntelliSense. Missing comments do not fail the build
  — SA1600 and CS1591 are off — reviewers enforce.
- **A `<param>` or `<returns>` tag says something the name does not, or is
  not written.** The analyzers ask for one on every parameter and result of
  a documented member that is public (SA1611, SA1615, SA1618), and there it
  is the price of a published API: write it, and make it carry a fact where
  there is one — the unit, the range, what null means, who owns the result.
  They ask for nothing on internal types, on private members, or in test
  projects, and the compiler's all-or-nothing check (CS1573) is off, so a tag
  there is a choice, one parameter at a time: `<param name="logger">The
  logger.</param>` restates the declaration and is deleted; "the instance id
  the lease is taken under" stays. A type that is public only by habit pays
  for it in such tags; make it internal before documenting it.

## Conventions

- File-scoped namespaces. One `using` per line.
- `nameof` for member names, never string literals.
- Pattern matching and `switch` expressions where they read more clearly than
  `if`/`else` chains — not as a reflex.

### Configuration

- A component binds its settings from one configuration section named after
  it, into one options class, and reads nothing else from configuration.
- **The options class is the whole settings tree.** A sub-section's type is
  nested under the property that binds it — `ThingOptions.StoreOptions`,
  and `ThingOptions.StoreOptions.PartitioningMode` for an enum only that
  sub-section uses — as deep as the tree goes. One file then holds every
  setting, its default and its reason, and a nested name never repeats the
  outer one. A type used by more than one options class is not nested. A new
  class bound from configuration, an application's settings or a tool's
  settings file, or holding a command line's parsed values, is named
  `XOptions`, the platform's word (`IOptions<T>`), at any depth. One
  already named `XSettings` is no finding, and is renamed only alongside
  other work on it; one whose library gives it a `...Settings` base keeps
  that word. Any other class takes the name that fits it.
- Connection strings live under `ConnectionStrings`, where every .NET host and
  tool expects them, never inside the section. The section carries a
  `ConnectionStringName` setting, resolved with `GetConnectionString(name)`,
  with the component's own name as the default; that is what the reference
  libraries do and what an operator looks for.
- A setting that shapes something created once — a schema, a store, a queue —
  is recorded where it was applied and compared on every later start, so a
  changed setting is refused rather than silently disagreeing with what
  exists.

### JSON

Before code writes or reads JSON, or sets up a host's JSON options, follow
[csharp-json-rules.md](csharp-json-rules.md).

### gRPC contracts

For a `.proto` file, the assembly that holds it, and how the implementation
of a gRPC service is named, follow
[csharp-grpc-rules.md](csharp-grpc-rules.md).

## Testing

For writing and validating unit tests — stack, naming, fakes, in-memory
database — follow [csharp-unit-tests-rules.md](csharp-unit-tests-rules.md).
