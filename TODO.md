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
- **What is stored where, then which assemblies, then the pipelines.** Three
  decisions, each waiting on the one before. First a review of how the
  gateway keeps its own tables beside the store's, and of the levels it
  knows (store, tenant, partition, database): what a newer Polecat gives
  for tenants is read first, since something the gateway built may now be
  the store's. It comes before the ports are split (below), which follow
  the levels. Then where the code sits, and from that the assemblies built
  and the ones released, with the split of a backend by store library and
  by database in view (`PLANNED.md`, *Marten backend*). Then the pipelines,
  to publish packages to a private feed, which also closes the entry
  above. The first is under way: what a newer Polecat gives was read and
  replaces nothing built here, and the platform's shape is planned
  (`PLANNED.md`, *The control plane, and what configuration holds* and
  *Two planes, and what passes between them*). Four questions of it are
  open: for how long an instance serves from what it holds while the
  control plane cannot be reached; whether policy moves to the database as its
  authority or stays configuration that the database records and holds
  every instance to; whether a store is one journal, as the registry of
  stores has it, or may span several, as `GLOSSARY.md` has it, which
  decides the unit a registry activates; and how a store's catalog stands
  to the control plane, which `GLOSSARY.md` now names, since tenants and
  credentials are said to be the catalog's and are the control plane's in
  the plans. Close by: each decided with
  the user and written where it belongs, in that order.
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

- **A client's subscription is written twice.** To be judged, with both in
  the one layer: whether `StreamSubscription` and `CatchUpSubscription`,
  which a persistent subscription reads its stream through, can be one.
  They catch up and follow alike, a shape at a time. They differ in what
  they say: a client is told where the stream ends, that it has caught up,
  that it has fallen behind, and a checkpoint at its own interval, which
  for a virtual stream costs two more reads of the store; a persistent
  subscription is told every stretch that was skipped and none of the
  rest.

- **Allocations have not been looked at.** Features come first; a pass over
  what the hot paths allocate comes after, by measurement
  (`agentics/rules/coding/measuring-speed.md`). Known to be there: a
  `CatchUpSubscriptionMessage` is an object for each event a persistent
  subscription is handed, where the item before it was a struct; it was made
  two record classes for the shape, one type a case, as Core's
  `SubscriptionMessage` is. Close by: the pass, with figures.

## Simpler code and clearer seams, from a review

A reading of the three libraries after `StreamPosition` took its kind and
before the client for each stream is built (`PLANNED.md`). Nothing here
changes what the gateway does. What the client's rebuild waited for is
done: one place in the server that judges a stream's name
(`StreamDescriptor`), the kind of position stated on the wire, and a
manager that holds the rules of persistent subscriptions, a consumer's
connection among them.

- **The server reads a stream by its shape in several places.** `$all`, a
  virtual stream and one by ordinal are one read where a caller asks the
  store by the stream and the kind of position (`StreamStoreExtensions`, and
  a record's `GetPosition`): the bounded reads, a persistent subscription's
  read of one event and a subscription's description tell a plain stream
  from the rest and nothing more. `CatchUpSubscription` takes a
  `StreamPosition` and finds the end itself. It still follows a stream in
  four ways, and that is not for the read: a plain stream is followed at
  the router by revision, `$all` and a virtual stream by sequence, `$all`
  under a filter through the scan with checkpoints, and by ordinal on the
  sequencer's numbering with no router. A reader for each shape would
  leave all four, so none is built, and a plain stream is not put behind
  the extensions. The shapes are still told apart twice, in
  `CatchUpSubscription` and in `StreamSubscription`: the entry above.
- **A reset and a stream's metadata are worked in the backend's adapter.**
  About 150 lines of read, decide, write and try again in
  `PolecatStreamStore` call nothing of the store library's. Close by: move
  them above `IStreamStore`, which loses three members and gains the read of
  a metadata stream's state. The append to several streams decides the same
  metadata inside its one transaction, so the decision is a function both
  the manager and the adapter call, and only the calls and their retries
  move.
- **Two ports are wider than what takes them.** Of `IStreamStore`'s
  nineteen members thirteen throw for the store of all tenants; the ordinal
  sequencer takes the whole `IPersistentSubscriptionRepository` to hold one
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
- **Small things, left of a first pass.** The parked and the outbox
  queries written once, if the mapping takes an interface in a query; and
  "head" and "numbering" in the server's own comments and in the
  subscriptions' wire comments, where the client's, Core's and the shared wire
  glossary are done. Close by: each with the change it sits beside.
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
  - Optional: the static `OrdinalSequencing` becomes
    `OrdinalSequencerRegistration`. The rest of the sequencer's names hold:
    `OrdinalSequencer…` is the actor, `OrdinalSequencing…` its activity.
- **Not yet decided.** Close by: a decision on each, then the same pull
  requests.
  - Namespaces: `Tenancy` out of `Auth`; the backend's `Schema` and
    `Sequencing`. The server's `Subscriptions` is made (`DESIGN.md`,
    *Conventions the code relies on*), and the id of the instance sits in its
    registry, which `Sequencing` takes for it: it belongs beside
    `InstanceAddress`.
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
    records' `…Message`, and `PersistentSubscriptionRowExtensions`;
    `StreamFollowing` against the persistent subscriptions' `Seat`;
    `DisabledOrdinalSequencer` stands in for the host;
    `SubscriptionParkedNumber` reads as a number; `OrdinalLinkType` has no
    zero; `NoTenantProvisioning` as `NullTenantProvisioner`; and, optionally,
    the nested `…Settings` as `…Options`, with `DeletionLevel` nested
    under its own.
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
