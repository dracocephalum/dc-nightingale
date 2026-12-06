# C# coding rules

Apply to every C# project in this repository, tests included.

Formatting is enforced by the build — root `.editorconfig`, `stylecop.ruleset`,
warnings as errors — so it is not repeated here. This file covers what the
build cannot check.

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
  parameter.** Least of all
  one that makes a collaborator where none is given: two objects meant to
  share one then each get their own. A parameter most callers cannot give
  and no settings file can hold, a table of delegates, may be optional:
  last, with its reason in its `<param>`. A class made for each use around
  what its caller already has, a file over a stream, follows the
  platform's habits instead, `leaveOpen = false` among them.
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
  ships keeps the rest. The surface leaks where the consumer calls `protected` or
  `internal` members, or is handed pieces it only hands back. The whole is
  reviewed before the first release without a label,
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
  Not where no caller would catch two of them together. Misuse by the caller stays the platform's:
  `ArgumentException`, `ObjectDisposedException`.

## Waits, delays and timeouts

- **A timeout needs a reason of its own.** Two good ones: the wait holds
  something that should not be held for long, a database command, a lock, a
  connection, or waits on someone outside the process who may never answer;
  or the caller has something better to do than wait, such as reporting
  progress and waiting again. "So that a hang shows up" is not one.
  A hang is a fault with a cause, and a limit added to expose it hides the
  cause behind a number and fails on a slow day. Find what never arrived.
- **A call that can block on something outside the process takes the
  overload with a timeout, where there is one.** That is the first reason
  above: an awaited call to a database, a network service or another process
  holds a connection while it waits, and the other side may never answer.
  Most such calls offer it, a command timeout, a deadline, a `timeout`
  argument; prefer that to a wait built around the call, because the callee
  can then stop its own work and release what it holds. Where the duration
  is long, it is a named value a test can shorten, as below.
- **A stream has no single call to put a timeout on.** An `IAsyncEnumerable`,
  a subscription, a channel reader waits between items for as long as there
  is nothing to send, which is what it is for; a quiet stream is not a slow
  one. Do not wrap each `MoveNextAsync` in a timeout to find out whether the
  other end is alive. If the code must know that, and only then, the source
  sends a heartbeat on an interval and the reader gives up when several are
  missed: the wait is then for something that is promised to arrive. A
  heartbeat is machinery on both ends and a reason to disconnect a healthy
  peer on a bad day, so it is for the critical case where silence cannot be
  told from failure any other way, with the reason written beside it.
- **A background loop never ends in silence.** A loop that follows, polls or
  renews for others, and that ends for any reason but being stopped, records
  why, logs it, and fails everyone waiting on what it produces, at once and
  from then on. The quiet alternative is a caller that waits for good on
  something that will never come, with nothing in any log.

      try
      {
          while (!stopping.IsCancellationRequested) { await FollowOnceAsync(stopping); }
      }
      catch (Exception) when (stopping.IsCancellationRequested) { }   // stopped
      catch (Exception exception) { Fail(exception); }                // not stopped: say so

  Catch a cancellation as "stopping" only when the loop's own token asked for
  it. One that came from anywhere else is a failure like any other.
- **Know what a dependency's wait does when nothing happens.** A library
  call that waits for an event often gives up after a time of its own and
  throws. On a quiet system that is the normal case, once per interval, and
  a loop that takes it for its end stops for good the first time nothing
  happens for that long. Read what the call throws when idle before writing
  the loop around it, and test the idle case.
- **Ask, then look; never look, then ask.** A reader that finds nothing and
  then asks "is there more to come?" can be told "no" about something that
  arrived between its look and its question, and wait behind it for good.
  Take the answer first: if it was "nothing more" before the look began, the
  look saw everything.
- **No long duration is a literal at its call site.** A lease, an interval, a
  wait given to a library: each is a named value in one place, with what it
  is for.
- **Where the code owns the wait, time goes through `TimeProvider`**:
  `Task.Delay(interval, timeProvider, token)`, `WaitAsync(timeout,
  timeProvider, token)`. A test then moves the clock and waits for nothing.
- **Where a library owns the wait, the duration is passed in** and kept as a
  value a test can shorten. `internal`, reached through `InternalsVisibleTo`,
  when no host has a reason to change it: not every duration is a setting,
  and a public option is a promise.
- **Durations that depend on each other are derived, not set side by side.**
  A lease renewed at a third of its length is `lease / 3`, not a second
  constant: shortened for a test, the lease keeps the room it had for two
  failed renewals. Two constants that only happen to be in ratio stop being
  so the first time one of them is changed.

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
- **A gRPC service implementation is named for its proto service plus
  `Service`, and overrides the rpc names as generated.**
  `TenantsService : Tenants.TenantsBase` with `override Task<TenantResponse> Create(...)`,
  not `TenantService` and not `CreateAsync`: the chain from proto to generated
  base to implementation reads as one thing and is found from either end. The
  plural is the proto's, not a breach of the singular unit noun, which the
  types behind the implementation keep (`TenantStore`, `Tenant`,
  `TenantManager`). Generated names are the generator's and are never wrapped
  or renamed for style.

### Choosing a name

The rules above say how a name is spelled; these say which name. They are
applied before a name is settled, because a name is cheapest to change on
its first day. A tool's commands, options, settings keys and files are
named by [`../command-line.md`](../command-line.md).

**1. Name a thing for what it is, by its term of art.** Describe it in one
sentence: how it is allocated, divided, owned and released, or what it holds
and who reads it. Then look for the established term whose definition is that
sentence. A term of art brings its definition with it. A name built from the
thing's purpose says only what it is for, which fits anything: memory to work
in can be the stack, a pool or a `byte[]`.

| Instead of | Write | Why |
|---|---|---|
| `WorkingMemory`: one native block per owner, carved into fixed places, freed whole | `BufferArena` | that sentence is the definition of an arena |
| `ConnectionCache` that lends a connection and takes it back | `ConnectionPool` | a pool lends; a cache keeps copies |
| `Priority`, the lowest run first | `Order` | the platform's word (`IOrderedFilter.Order`), and it carries its direction |

- **The platform's own term first**, where it has one: `Order`, `Pool`,
  `Options`, `Builder`, `Factory`. Then the one its libraries have made
  familiar: `Usage` (`AttributeUsage`), not `Use` or `Purpose`.
- **Look for a collision, in the platform's names and in ours.**
  `WorkingSet` already means a process's resident memory
  (`Process.WorkingSet64`). `Frame` means a stack frame. `BeginX`/`EndX`
  mean the old asynchronous pattern. A method named as one of our own types,
  `Constant(...)` beside the type `Constant`, is a second kind of clash.
  A clash counts where the two names meet the same reader.
- **The number matches the thing.** One object takes a singular noun, many a
  plural or a collection noun (`Buffers`, `Inventory`): `WorkingBuffers` for
  one arena reads as a collection.
- **Every related name derives from the noun, its operations included.**
  Copies of an arena stacked for nested calls are a stack, so
  `Arena.Push()`, `Arena.Pop()` and `Arena.Depth`, not `EnterLevel()`,
  `ExitLevel()` and a `-1` meaning "nothing open". A concept known by
  several words is misnamed, or is two concepts: `WorkingMemory`, held as
  `context.Working`, chosen by `WorkingBuffers.Block` and divided into
  `BufferRegion`s, was one concept under four words.
- **A generic word is scoped.** `Level`, `Mode`, `Kind`, `Data`, `Info` and
  `Manager` say nothing alone: `CallbackDepth`, `BufferPlacement`,
  `TenantManager`.
- **A property drops the words its owner already says, never the word that
  tells it from its siblings.** A context's one `BufferArena` is
  `context.Arena`, and `Arena.Register()`, not `RegisterArena()`. In a
  compound the last word is often the generic one: beside that arena, which
  is memory too, the state's memory is `context.StateMemory`, not
  `context.Memory`. Where nothing narrower fits, a property takes its type's
  name, `public StateMemory StateMemory { get; }`, which C# resolves on
  purpose (the *Color Color* rule of its specification).
- **A name uses only concepts its type shows or every reader already
  knows.** `HasSameIdentityAs(other)` on a type with no `Identity` leaks
  what is inside; `IsEquivalentTo(other)` leaves it to the parameter's
  type. `IsSubsetOf` and `StartsWith` use what every reader knows.
- **A vocabulary taken from a domain is kept whole.** Types that mirror a
  language's keywords or a standard's terms keep them, even where an
  analyzer objects: a SQL parser's `Clause.Select`, `Clause.Case` and
  `Clause.End`, though CA1716 flags each as a Visual Basic keyword. The
  value is the mapping, and one member renamed to please an analyzer breaks
  it. Suppress the warning on the narrowest scope that holds the set, with
  its reason. Where the compiler forces a change, change the whole set one
  way, by an affix, never one name at a time.
- **Test it on the `<summary>`.** If the first noun phrase of the type's
  summary is not its name, the summary has found the better name.

**2. Name a value for the question its reader asks of it.** Ask who reads the
value and what they want to know when they do. The question's noun is the
name, and the answers are its values.

| Value | Its reader asks | Name |
|---|---|---|
| where a procedure takes its buffers on entry | where do I take them from, now? | `BufferSource { None, Arena, Stack }`, as `region.CurrentSource` |
| a context's choice for its buffers | where should this context keep them? | `BufferPlacement { Default, Arena, Stack }` |
| when a missing download is fetched | when do I fetch? | `FetchPolicy { Once, Never, Always }`, in place of an `Offline` bool and a separate `Restore()` |

- **A yes-or-no answer is a bool whose first word says who answers.**

  | First word | Who answers | Examples |
  |---|---|---|
  | `Use` | the caller, by choosing | `UseArena`, `UseShellExecute`, `UseCookies` |
  | `Is`, `Has`, `Can` | the reader, by looking | `IsEmpty`, `HasValue`, `CanSeek` |
  | `Should` | the code, by working it out; usually a method given what it decides on | `ShouldRetry(exception)`, `ShouldSerializeName()` |

  A state name on an instruction misleads. `IsOnStack`, read on entry to
  mean "take your buffers from the stack", reads as "are we on the
  stack?". A `Should` property the caller sets is a setting that reads as
  advice: `UseX`.
- **A word that is both a verb and a noun never stands alone in a bool**:
  `List`, `Record`, `Run`, `Order`, `Cache`, `Update`. An `if` reads its
  condition as a sentence, and `if (options.ListOnly)` reads both as "list,
  and only that" and as "only the list". `IsListing` reads one way.
  Elsewhere its type settles it: `int Order` is a noun.
- **A third answer makes an enum, never a second bool.** `IsOnStack` and
  `IsOpen` side by side would allow four states where three exist.
- **Two questions are two values**, even when their answers look alike.
  `BufferPlacement` and `BufferSource` share `Stack` and `Arena`; the first
  is the host's choice, read once by a context, the second an instruction,
  read on every call and changed as calls nest.
- **Zero is the value a reader gets without choosing**: `default(T)`, an
  unset field, a new array, a property missing from the JSON. So it is the
  one that is safe to get by accident.
  - **`None` where that is "nothing yet"**: `BufferSource.None` sends a call
    through the path that opens what is missing, rather than to an address
    that does not exist.
  - **The default answer itself otherwise**: `BufferPlacement.Default`, the
    translation's choice; `FetchPolicy.Once`, what a caller who chose
    nothing wants.
  - **No `None` where "no answer" is not a real state**: it is one more
    value every `switch` has to handle.
  - **Where zero is taken already, `None` takes another number** rather
    than renumbering a value stored or sent as a number; the member at zero
    is then checked for being safe to get by accident.
  - **A `[Flags]` enum's zero is always `None`**, as `FileShare.None`: no
    flag set is zero by arithmetic.

**3. Qualify a noun only where it has more than one reading, with the word
that says which.** Every qualifier implies a counterpart; where the
counterpart exists, the qualifier is information, and where it does not, it
is noise.

| Qualifier | Its counterpart | Example |
|---|---|---|
| `Current` | the values before and after | `region.CurrentSource`, switched as calls nest; `CultureInfo.CurrentCulture` |
| `Embedded` | the same thing read from elsewhere | `ReadEmbeddedSummary()`, beside a summary file on disk |
| `Local` | the shared one | `LocalVariables`, from a git-ignored file beside the shared settings |
| `Default` | one that was chosen | `BufferPlacement.Default` |
| `Requested`, `Effective` | each other | `RequestedPlacement` and `EffectivePlacement` |
| `Expected`, `Actual` | each other | a test's two values |

- **No qualifier without a counterpart**: `New`, `Real`, `Temp`, `My`,
  `Actual` with no `Expected`, `Current` on a value that never changes.
- **A relative qualifier names an owner the reader has to find**: `Own`,
  `Self`, `Other`, `Parent`. It is used only where the enclosing scope names
  exactly one owner: `OwnBytes` in one project's summary. A name that is
  shared, imported or passed on says what it is instead: `ApiVersion`, not
  `OwnMajorVersion`, in a file that several libraries import, where "own"
  could be any of them.

**4. A name derived from another adds one affix per role, the same
everywhere.**

- **The platform's word for the role, where it has one.** `XCore` for the
  method that does the work behind a public `X` that checks first, as
  `DisposeAsyncCore()` in the asynchronous dispose pattern; `XAsync`,
  `TryX`, `XOptions`, `X.Tests`.
- **One affix per role.** `Top_body` beside `Top_opens_arena` is two
  conventions; `TopCore` and `TopWithArena` is one. Never an order or a
  vague part: `Process2`, `ProcessInner`, `ProcessImpl`, `NewProcess`.
- **Generated code follows the generator's own rules,** written down where
  the generator is: what a source name becomes, and why no source name can
  collide with what is derived from it. Safe beats idiomatic there:
  `_TOP_core` keeps the source name `TOP` whole and starts with a character
  no source name can, where `TOPCore` could be read as a name of its own.

**5. A rename covers every use in the same change**: code, documents,
settings, tests, the names of files. Before a first release no alias is kept
for the old name.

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
  `.GetAwaiter().GetResult()`. `ConfigureAwait(false)` in `libraries/` only.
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

- **Why, not what.** The code says what. The comment says why this way: the
  requirement, the constraint, the trade-off, the alternative rejected.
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

- **One definition of how the repository serializes, and nothing serializes
  without it.** A static class in the component every other one references
  holds the options; a call to `JsonSerializer` with no options, or with a
  set made on the spot, is a second opinion about what the JSON looks like.
- **The default: web defaults, enums by name, non-ASCII as itself.**
  Camel-case property names, read without regard to case; numbers readable
  from strings; `JsonStringEnumConverter`, so a payload carries `"Shipped"`
  and not `2`; and the relaxed encoder, so `é` is written as `é` and not as
  an escape. Everything JSON requires escaped still is.
- **One initializer, used by the library and the host alike.** The settings
  are applied by a single method. The static default is built by calling it,
  and an extension method on the service collection calls it on the host's
  own JSON options, minimal endpoints and controllers both, so what the
  library writes and what the host serves cannot drift:

      public static class ThingJson
      {
          public static JsonSerializerOptions Default { get; } = Configure(new JsonSerializerOptions());

          public static JsonSerializerOptions Configure(JsonSerializerOptions options, IHostEnvironment? environment = null)
          {
              options.WriteIndented = environment is not null && !environment.IsProduction();
              options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
              options.PropertyNameCaseInsensitive = true;
              options.NumberHandling = JsonNumberHandling.AllowReadingFromString;
              options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
              if (!options.Converters.OfType<JsonStringEnumConverter>().Any())
              {
                  options.Converters.Add(new JsonStringEnumConverter());
              }

              return options;
          }
      }

      public static IServiceCollection AddThingJson(this IServiceCollection services, IHostEnvironment? environment = null)
      {
          services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => ThingJson.Configure(o.SerializerOptions, environment));
          services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => ThingJson.Configure(o.JsonSerializerOptions, environment));
          return services;
      }

  The settings are written out rather than taken from
  `JsonSerializerDefaults.Web`, because the host's options already exist when
  they are configured and cannot be constructed from a default.
- **Indented for a person, outside production, and only the host's JSON.**
  The initializer takes the host's environment as an optional argument:
  given, and anything but production, the JSON is written indented, which is
  what someone reading a response while working on the service wants. Not
  given, it is compact, and the static default is always built without it:
  indentation is part of the bytes, so options that pass a document through
  must never have it. In a repository whose defining component must not
  reference hosting, a client built on it for one, the initializer takes a
  plain `bool` and the extension method, which lives with the host, works it
  out from the environment.
- **A variation is derived, never defined again.** JSON whose property names
  are read as configuration paths keeps them as declared, so they match a
  settings file: `new JsonSerializerOptions(ThingJson.Default) { PropertyNamingPolicy = null }`,
  a named property beside the default.
- **A document passed through is not changed by any of this.** A naming
  policy and an enum converter act on a type's own properties and values; a
  parsed document has neither, and its names and text are written back as
  they came. Only the encoder matters to it, which is why the relaxed one is
  in the default. Where a component returns JSON it did not write, hold that
  with a test that compares the bytes.

### gRPC contracts

- The contract is its own assembly, `<Prefix>.Protocols.<Stack>` —
  `Protocols.Grpc` — holding the `.proto` files, the generated code and the
  conversions to the domain types, and referencing the domain assembly and
  nothing else: the domain carries no wire package, the compiler holds that
  line, and a second stack is a sibling that never references the first.
  The `csharp_namespace` is that assembly's root plus `.V1`; the proto
  package is the versioned API name (`<org>.<product>.v1`), named for the
  API and not the transport, because the package is what goes on the wire.
  Both carry the version from the first draft: renaming either later changes
  every generated type, and renaming the package changes the wire. The
  language-neutral rule, and what crosses between the generated types and the
  domain, is [`../architecture.md`](../architecture.md).
- Services are named by area — `Streams`, `Subscriptions` — never after the
  product, which clashes with the namespace, and never after a domain type,
  which clashes with the type. Enums and messages that mirror a domain type
  get a wire-specific name (`ReadDirection`, `StreamBounds`).
- One folder holds every `.proto`, split by area the way the reference
  protocol is; the `Protobuf` item sets `ProtoRoot` to that folder so the
  files can import each other, and a file that holds only messages sets
  `GrpcServices="None"`, or its empty generated file fails `SA1518`.
- Errors cross the wire as `google.rpc.Status` with an `ErrorInfo` detail
  whose reason is an enum in the contract; the client maps reasons to the
  shared exceptions and leaves unknown reasons as the transport exception.

## Testing

For writing and validating unit tests — stack, naming, fakes, in-memory
database — follow [csharp-unit-tests-rules.md](csharp-unit-tests-rules.md).
