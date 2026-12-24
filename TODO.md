# TODO

Open items for this repository that are not a ticket yet: steps
initialization could not finish, decisions deferred, manual actions still
owed. Each entry says what would close it, so it can be picked up cold. When
an item becomes real work, open a ticket and remove it from here; when it is
done, remove it. An agent that leaves something unfinished, blocked, or
undecided adds it here rather than mentioning it once in a conversation.

## Initialization

- **Change tracking is `none`.** `.agentics.yaml` records no tracker, so
  branch names and pull-request titles carry no ticket. Close by: when the
  repository has a tracker, set `change-tracking.tracker: github-issues`.

## Decisions pending

- **Cross-component references are project references, not packages.**
  `agentics/rules/layout.md`, *Components reference each other as packages*,
  allows this as a recorded workaround while no package feed exists; each
  such reference carries the comment `agentics/rules/layout/dotnet.md`,
  *References between components*, gives, in its project file: the
  server and the client reference `core`, and the server's backend has it
  through the server. Close by: publish
  `core` to a feed and replace each of those with a `PackageReference` at a
  version. The sample program references the client and the server's
  backend by project too, and stays so: the same rule allows it to a
  component that is never released, with no comment. Wherever a project
  reference stands, the line rate at the root of a coverage report is wrong
  for a component that references another: the referenced component's
  assembly is built from source and instrumented too, and counts for only
  as much of it as this component's tests happen to reach. Read the rate
  of the component's own assemblies, each a `package` element of the
  cobertura file, not the root's.
- **An archive's expected-revision check is not atomic with the archive.**
  The store reads the stream's revision, compares, then archives in the same
  session; an append that lands between the two is archived with the rest,
  so the outcome is still an archived stream, but the check passed on a
  revision that was no longer current. Close by: a conditional archive
  statement that carries the expected revision, which is asked for in
  `UPSTREAM.md`.
- **A virtual stream read across all tenants does not seek.** The indexes
  behind `$ce-` and `$et-` lead with the tenant, and a read under the
  wildcard names none, so it scans the index or the table with the category
  or type checked on every row: a full scan for a rare one. One tenant and a
  store of one tenant are fine, since the read names the tenant or the
  store's default one. Close by: the wildcard read becomes one seek per
  tenant of the directory, merged in position order in process, each asked
  for the next page's worth only, with an integration test over several
  tenants. Stores partitioned by tenant refuse the wildcard already.
- **A client cannot see which strategy keeps the sequence heads.** The tails
  choose the partition horizon, the transaction horizon or the best-effort
  strategy once, at start, and say so only in the server's log, naming the
  grant at each step down. Close by: a field for it in the server features
  response, beside `SupportsOrdinals`, filled from `SequenceTails.Strategy`,
  with a test of each value.
- **An event can be appended that no client can read back.** Neither side
  sets gRPC's message limits, so both keep the defaults: the server receives
  at most 4 MB in a message and sends any size, and the client the same the
  other way round. An append sends one event a message and a read returns
  one event a message, so 4 MB is a limit on one event, not on an append. But
  a recorded event is larger than the proposed one, since it carries the
  stream name, revision, position, time and metadata the proposal does not,
  so an event just under the server's limit is stored and then refused by
  every client that reads it, catch-up and persistent subscriptions
  included, and the stream stalls on it. Binary data makes large events more
  likely. Close by: the first of a set of tunables, a size the server
  receives in one message, set on its gRPC options and checked at
  registration, and a connection-string setting for what the client
  receives, which by default exceeds the server's by the most a recorded
  event adds; a test appends an event at the server's limit and reads it
  back, by stream and by subscription. Another of the set: the total of an
  append to several streams, held today to one append's count though the
  store writes each stream as its own command (`PLANNED.md`).

- **The server has a catch-up subscription and the streams service does not
  use it.** `CatchUpSubscription` is what a persistent-subscription group
  reads its stream through: catch up in pages, then what the router brings.
  The streams service serves a client's catch-up subscription by loops of
  its own, one for each kind of stream, that do the same and also tell the
  client where the stream ends, when it has caught up and when it has
  fallen behind; the two share only the scan window and the tail's wait for
  the numbering. Close by: the service's loops built on the one
  subscription, which then says what the notes need, the stream's last at
  each catch-up among it, with the service's tests holding what a client
  sees. To be decided with it: whether the subscription then delivers
  Core's own `SubscriptionMessage`, whose `Recorded` and `Checkpoint` the
  server's `CatchUpSubscriptionMessage` repeats. On the client's path the
  message would be the same from the subscription to the client, and one
  type would save a translation; on a group's path a recorded event becomes
  a delivery and a checkpoint is consumed in the server, so the public type
  would pass through code that is none of the client's contract.

- **Allocations have not been looked at.** Features come first; a pass over
  what the hot paths allocate comes after, by measurement
  (`agentics/rules/coding/measuring-speed.md`). Known to be there: a
  `CatchUpSubscriptionMessage` is an object for each event a group is
  handed, where the item before it was a struct; it was made two record
  classes for the shape, one type a case, as Core's `SubscriptionMessage`
  is. Close by: the pass, with figures.

## Simpler code and clearer seams, from a review

A reading of the three libraries after `StreamPosition` took its kind and
before the client for each stream is built (`PLANNED.md`). Nothing here
changes what the gateway does. The first two come before the client's
rebuild, which they make a re-shaping and no more.

- **What a stream can do is decided in eight places, and they disagree.**
  Both gRPC services, the group's definition and its runtime, the catch-up
  subscription and Core's `StreamNames` each hold a part of it. Core takes
  an ordinal on `$de` that the server refuses; two refusals name three kinds
  of virtual stream where six can be read; a group's kind is found from its
  name by one rule and a stream's by another. Close by: one internal type in
  the server, made once from a name, that holds the stream's shape, its
  kinds of position and what it takes (an append, a filter, a group, its
  metadata), each with its refusal; both services ask it, and the planned
  call for a stream's capabilities answers from it. `ResolvePositionKind`
  and `ResolvePosition` then leave Core. The read and the subscription state
  their kind on the wire first, in `StreamRange` and
  `SubscriptionConfirmed`, as a group's answers already do, so the client
  reads no name to learn it.
- **Groups have no manager.** Tenants and credentials each have one, for
  whichever transport carries the request; a group's lease, its owner and
  its host's start and stop are worked by the gRPC service, which hands its
  own transport's exception to the runtime as a group's cause of failure.
  Close by: a `SubscriptionGroupManager` that owns create, update, the
  owner, replay and a host's life, and throws Core's exceptions; the service
  keeps the wire. Creating a group only where there is none (`PLANNED.md`)
  compares settings there.
- **A refusal is mapped to its status by hand at forty call sites.**
  `NightingaleErrors.TryTranslate` knows a part of Core's exceptions, and
  the rest are caught one by one, not always alike: a stream name too long
  is one reason from `Append` and another from `AppendToStreams`. Close by:
  the whole table in `TryTranslate`, applied by one interceptor; a service
  keeps a catch only where it adds what the exception lacks.
- **The server reads a stream by its shape in six places.** Plain, `$all`,
  virtual and by ordinal are told apart in the bounded reads, the
  subscription loops, the catch-up subscription, the group's runtime and a
  group's description, and four bounded reads are near copies. Close by: a
  reader for each shape behind one small surface (a page, the range, a
  record's number), chosen once. `CatchUpSubscription` takes a
  `StreamPosition` and finds the end itself, which the entry on the streams
  service's loops, above, needs first.
- **A reset and a stream's metadata are worked in the backend's adapter.**
  About 150 lines of read, decide, write and try again in
  `PolecatStreamStore` call nothing of the store library's. Close by: move
  them above `IStreamStore`, which loses three members and gains the read of
  a metadata stream's state.
- **Two ports are wider than what takes them.** Of `IStreamStore`'s
  nineteen members thirteen throw for the store of all tenants; the ordinal
  sequencer takes the whole `ISubscriptionGroupRepository` to hold one
  lease. Close by: a port for reads by sequence that the tenant's store
  extends, with `OrdinalsEnabled` on `ITenantStores`, since it is the
  store's and two callers fetch the default tenant's store to ask it; and an
  `ILeaseRepository`. Whether the repository's retries move up with it is
  to be decided: the fenced write's is a part of the fencing.
- **The backend's adapter repeats itself.** The store's table names and the
  lookup of a tenant's partition key are written in seven files, where the
  store library now gives the events' and the streams' names
  (`StoreOptions.SchemaResolver`); the two appends wrap events and check the
  expected state twice; `$all` and a virtual stream are one read written
  three times; the row mapper both readers use sits on one of them. Close
  by: one type for the names, one extension for the partition key, and the
  shared parts named once. The names the store library keeps internal (the
  registry of partitions, its column) are a row for `UPSTREAM.md`.
- **On a store partitioned by tenant, a read by sequence names no
  partition.** Every index there is aligned to the partition key and the
  table's key is the sequence then the partition key, so a read that gives
  the tenant alone seeks every tenant's partition and keeps one. A stream's
  read and a read by ordinal name the key; `$all`, a virtual stream by
  sequence, a scan, a count and the tails' look for new positions do not.
  The answers are right, the tenant being in every predicate; the cost grows
  with the number of tenants. Close by: the partition key in the one place
  those reads begin (`VirtualStreamReader.QueryLive`) and in
  `SqlServerSequencePositions`, held by a test that forces the seek, as the
  stream's read is.
- **Small things.** A public `StreamPosition.From(value, kind)` for the five
  spellings of it; `NackAction` and `Direction` converted in
  `WireConversions` as the other enums are; one request for a replay and a
  skip, which are the same message twice; the client's two reads, its two
  error wrappers and its two parked-message requests built once each; the
  parked and the outbox queries written once; `-1` for "none" in the
  group's definition, the runtime and a conflict's revision; "head",
  "numbering" and "marker table" in some seventy comments, and two comments
  of `IStreamStore` a replacement of words broke; `JsonEvent.GetMetadata`,
  which nothing calls; the fallbacks for a clock and a logger in the
  backend's registration, which are always there. Close by: one pull request
  or two.
- **Two faults found on the way, not fixed.** `StreamRouter.FailEveryone`
  empties the followers and leaves the count of followed correlations, so
  correlation ids go on being looked up; and the check of streams' states in
  an append to several takes a parameter a check, so past 2,099 checks the
  statement is refused by the database, now that the most events in an
  append has no ceiling. Close by: reset the count; page the checks as the
  binary bodies are, or refuse the setting above what one statement takes.
- **Every event read has its body parsed and written again.** The reason
  given is a read path that is gone. Close by: decide whether the bytes a
  client reads have to be the gateway's own spelling, by the tests that hold
  them and a measurement, and copy the column if not.

## Naming review, to come back to

The review of projects and types, reported on 2026-12-24 against the code
after the store's 6.5.0 upgrade, by the coding rules' *Naming* and
`agentics/rules/coding/csharp/csharp-choosing-names.md`. The repositories
were taken first; these wait. With no users yet, a rename keeps no alias.

- **Agreed, not yet done.** Close by: one pull request per component, Core
  and its protocol first, since their renames reach everything.
  - Public Core's `Group…` types take the reference client's
    `PersistentSubscription…`: `GroupSettings` becomes
    `PersistentSubscriptionSettings`, `GroupNotFoundException`
    `PersistentSubscriptionNotFoundException`, and the other three
    `Group…Exception`s likewise. The server's internal `SubscriptionGroup…`
    stays. `GLOSSARY.md` gains both terms: the persistent subscription is the
    thing, the group its name and the consumers that share it.
  - Optional: the static `OrdinalSequencing` becomes
    `OrdinalSequencerRegistration`. The rest of the sequencer's names hold:
    `OrdinalSequencer…` is the actor, `OrdinalSequencing…` its activity.
- **Not yet decided.** Close by: a decision on each, then the same pull
  requests.
  - Namespaces: the server's `Subscriptions`, and `Tenancy` out of `Auth`;
    the backend's `Schema` and `Sequencing`.
  - A common base for each component's exceptions, as the coding rules'
    *Design* asks where a caller catches two together, against the BCL
    bases Core's exceptions derive from today.
  - `StaleThresholdHorizon` becomes `BestEffortHorizon`, the strategy it is
    the horizon of.
  - `NightingaleSchema` and `EventStoreSchema` hold a schema's name, where
    `StoreSchema` is the tables: `…SchemaName`.
  - Smaller: `MetadataKeys` becomes `EventMetadataKeys`; the backend's
    `ServiceCollectionExtensions` becomes `NightingalePolecatExtensions`;
    `WireConversions` against `…WireExtensions`; the entities
    `SubscriptionOutboxEntry` and `SubscriptionParkedEvent` against their
    records' `…Message`, and `SubscriptionGroupRowExtensions`;
    `StreamFollowing` against the groups' `Seat`;
    `DisabledOrdinalSequencer` stands in for the host;
    `SubscriptionParkedNumber` reads as a number; `OrdinalLinkType` has no
    zero; `NoTenantProvisioning` as `NullTenantProvisioner`; and,
    optionally, the nested `…Settings` as `…Options`, with `DeletionLevel`
    nested under its own.
- **Members, the review's next level.** Close by: a review component by
  component, Core's public surface first: 135 of the 317 types are public.

## Tooling to revisit

- **The unused-using check reports nothing.** `dotnet format style
  <solution> --diagnostics IDE0005 --severity info --verify-no-changes`
  found no unnecessary `using` in any of the four solutions, on SDK
  10.0.400, while seven files imported a namespace they already sat inside
  and both C# language servers flagged them (CS8019, IDE0005). Those seven
  are removed; a scan for that one pattern is all that vouches for the
  rest, and a `using` that is unused for another reason would not be
  caught. Whether the rule is switched off by the shared `.editorconfig`
  or the ruleset, or the SDK's formatter skips it, is not known. Close by:
  find which, and either have the build or the formatter report
  unnecessary usings, or record here that the language servers are the
  check. If the cause is in the shared configuration, the fix belongs to
  the toolkit and arrives by a sync.
