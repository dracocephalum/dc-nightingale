# Planned

Features that belong to the product but are deliberately not built yet, each
with the approach already decided so it can be picked up cold. An entry moves
to a ticket when work starts and is deleted when it ships. Items owed soon are
in [`TODO.md`](TODO.md); deliberate behavioural differences from the reference event store are
in [`VARIANCES.md`](VARIANCES.md); what was weighed and set aside is in
[`UNSUPPORTED.md`](UNSUPPORTED.md); what is only an idea is in
[`IDEAS.md`](IDEAS.md).

## Authentication: what is left

Basic authentication is in (`VARIANCES.md`, *Authentication is Basic, roles
are three, and a credential has a tenant*). What
is left, in order:

- **The Bearer scheme.** External tokens first, validated against an identity
  provider's published keys with a claim mapping onto the same principal;
  tokens the gateway issues itself only if an application needs them without
  a provider, and then opaque and revocable, never a design of their own.
- **Rate limiting per peer** on refused credentials, beside the lockout per
  credential that is there.
- **A pepper that never leaves a key vault**, an implementation of the pepper
  step that asks the vault to HMAC, behind the same seam.
- **Access control finer than a role.** It comes first at a grain coarser
  than a stream, which grain is not decided; **stream ACLs**, the `$acl` key
  of stream metadata, come after that if at all, and the key is refused
  until then (*Stream metadata* below).

## Protocols beyond gRPC

The server is an application core with gRPC as one adapter over it
(`DESIGN.md`, seam 10), so a second protocol is a sibling, not a rewrite. The
shape, decided so nothing here is re-derived:

- **The ladder, by the reason a sibling exists.** Before any second stack, two
  things the gRPC contract gives away for the same proto and the same service
  classes: gRPC-Web, a middleware, carries unary and server-streaming calls
  through an HTTP/1.1 proxy and into a browser, and cannot carry client or
  duplex streaming, so under it a persistent subscription's acknowledgements
  go as a unary call; JSON transcoding, `google.api.http` annotations on the
  proto, gives a REST shape for `curl`, scripts and an OpenAPI document. The
  second stack proper is **SignalR**: full duplex where HTTP/2 cannot go, a
  browser client with no proxy, and its own negotiation from WebSockets down
  to server-sent events and long polling. A hub method streams both ways as
  `IAsyncEnumerable<T>`, so reads, subscriptions and a subscription's duplex
  map onto the seam without polling; the simpler shape, a server stream plus
  an acknowledge call on the same connection, is as good because the
  connection already ties them. Set aside, with the reason: Thrift and the
  other request-response stacks (streaming becomes polling, the least of the
  contract carried); RSocket (the right spec on paper, request-stream,
  request-channel and resumption built in, and a thin .NET implementation); a
  WebSocket with framing of our own (SignalR without the library); brokers
  such as MQTT, AMQP or NATS (a bridge, not an adapter).
- **Assemblies.** A second stack is `Protocols.<Stack>` beside
  `Protocols.Grpc`, referencing `Core` and never the other stack; its server
  adapter is `Server.<Stack>` with `AddNightingale<Stack>()` and
  `MapNightingale<Stack>()`, and its client adapter is `Client.<Stack>`; for
  SignalR a browser speaks to the hub with the JavaScript client directly, and
  `Client.SignalR` is the .NET adapter. When the first sibling arrives, the
  `Server.Grpc` namespace becomes an assembly and the client's transport seam
  becomes an interface in `Client` that each stack implements. The seam is
  defined in the core's terms — `IAsyncEnumerable<EventRecord>` for reads, a
  duplex of messages and acknowledgements for persistent subscriptions,
  resumable positions — and each stack's messages are its own, mapped at the
  adapter as the gRPC ones are (`agentics/rules/coding/architecture.md`), so
  the hub's messages are not the proto's.
- **Both at once.** Kestrel hosts several endpoints with different protocols,
  the hub beside the gRPC services on the same port if the host likes, and a
  stack with its own listener is a hosted service on its own port; the core
  never learns which listener a call came in on. Credentials ride where each
  stack carries them — metadata for gRPC, a bearer token in the header or,
  over WebSockets, the `access_token` query string for SignalR — and end in
  the same `NightingalePrincipal` and the same `Authorizer`. gRPC is the full
  contract; a sibling may carry a subset, and refuses what it cannot carry
  rather than quietly degrading. SignalR's receive-size limit is raised for
  appends, since its default is sized for chat.
- **Fallback in the client.** Safe because appends are idempotent by event id,
  reads are pure, subscriptions resume from a position and seats are per
  connection: a failover is a reconnect over another transport from the
  checkpoint, never a mid-stream migration. SignalR's own reconnect drops the
  streams in flight and is treated the same way. The redirect to a persistent
  subscription's owning instance maps one to one, the hub answers with the
  owner's address and the client connects there; a SignalR connection is
  sticky to one instance behind a load balancer, which the redirect rule
  assumes anyway. The server advertises its transports and their addresses
  through `ServerFeatures`; the client caches the table and falls back only on
  connection failure, never on a missing feature. On the very first connect
  the seed itself must answer.
- **The connection string.** The authority stays the seed list, as today;
  `transports=grpc,signalr` is the preference order, and a stack listed there
  is used only when listed; `signalr=:5000` or `signalr=h1:5000,h2:5000` is
  an explicit seed list for a stack, in the authority's own `host[:port]`
  comma idiom, for a network where discovery cannot work, the hub's path
  being the stack's own and fixed. One key, one value: a repeated key stays
  refused, and `@` never appears outside the userinfo.
  `nightingale+discover://` resolves per stack, by SRV name
  (`_nightingale-grpc._tcp`, `_nightingale-signalr._tcp`), when a cluster
  needs it.
- **gRPC-compatible derivatives, to look at when the contract is stable.**
  The same proto files under another generator or framing, each checked for
  a .NET server and client before it is counted on: Connect-RPC (gRPC,
  gRPC-Web and its own protocol over HTTP/1.1 and HTTP/2, JSON or protobuf,
  with browser, Go, Swift and Kotlin clients; no .NET server today, and its
  clients already reach this server through gRPC-Web); Twirp (JSON or
  protobuf over HTTP/1.1, no streaming at all, so no more than transcoding
  gives); protovalidate (the request checks as constraints in the proto
  instead of code in the services, if its runtime exists for .NET); Buf (the
  proto toolchain: lint and breaking-change detection against the published
  contract, which the repository has nothing for yet). Code-first stacks that
  drop the proto run the other way and are not candidates: the proto is the
  contract.

## KurrentDB's own protocol, as a second gRPC adapter

Our own proto in the same shape is settled; this is an add-on, not a change of
direction. KurrentDB's official clients would reach this server unmodified if
it also spoke their protocol, and the ports-and-adapters shape makes that a
sibling of `Protocols.Grpc` on the ladder above, not a rewrite: the proto
files, Apache-2.0 in the KurrentDB .NET client's repository under
`kurrentdb/protocol/v1` and `v2`, generate service bases that
`Protocols.Grpc.KurrentDB` and `Server.Grpc.KurrentDB` implement over the
same managers and the same `Authorizer`, and gRPC routes by full service
name, so both contracts sit on one Kestrel port. The copied proto files keep
their license header and copyright, `NOTICE` names them, and the adapter
says "compatible with", never more: the name is Kurrent, Inc.'s trademark,
and the server is theirs; only the client and its protocol are Apache-2.0,
and nothing of the server's source, which is under its own license, is read
into this repository.

When: once the gateway has most of what the reference's client calls, so
the adapter is a mapping rather than a list of `Unimplemented` answers. The
client discovers optional features through `ServerFeatures` and adapts, but
a core call it makes unconditionally fails in front of the application. What
that client calls unconditionally is in: stream metadata, `$maxAge`,
`$maxCount` and `$tb`, with the reference's delete as the gateway's reset,
`$acl` waiting on the authentication that is left (above); binary event
bodies (`VARIANCES.md`, *An event has two bodies*); `$bc-`, `$streams` and
`$category-`, by position and by ordinal; and multi-stream and conditional
appends, as `AppendToStreams`. Parity is never bought with the core's speed
(`GLOSSARY.md`, *Tier*).

What the gateway has that the reference does not, deferred delivery, a
client that resubscribes on its own, server-computed lag counts, waits for a
consumer that asks and is not in the way.

Decided since, on what it is built against and on how much of it reaches the
core:

- **The client is the reference, the current one first.** The adapter is
  built and tested against the up-to-date client, and serves an older one
  too: the client's v1 proto files still carry the package
  `event_store.client.*`, so a client from before the rename calls the same
  paths, and a client asks `ServerFeatures` before it uses what came later.
  The client has been Apache-2.0 since its 1.0.0; the server's terms are its
  own, and from its 26.2 a deployment of several nodes needs a license key
  where one node does not, which keeps some deployments on an older server
  and says nothing of which client they run.
- **The managers stay as narrow as the gateway's own protocols need.** What
  only that client needs is the adapter's: translation where it is another
  way of writing what a manager returns, a class of the adapter's own where
  it keeps state or puts several calls together, a session of batched
  appends, an acknowledgement by event id. It never decides again what a
  manager decides: who may, what a stream supports, what the host allows.
- **A manager grows for it in two cases only**: one of the gateway's own
  protocols needs the same thing, or the adapter could not be written from
  the managers and would have to reach a store, a tail or a router, which
  no protocol's service does.

What it takes, read from the client's source at its 1.3.0 tag, so nothing
here is re-derived:

- **Services.** `event_store.client.streams.Streams`,
  `...persistent_subscriptions.PersistentSubscriptions`, `...gossip.Gossip`,
  `...server_features.ServerFeatures`, `...operations.Operations`,
  `...users.Users`, `...projections.Projections`, and the v2
  `kurrentdb.protocol.v2.streams.StreamsService`. A connection string with
  no gossip seeds never calls `Gossip`. `ServerFeatures.GetSupportedMethods`
  is called at connect, and an `Unimplemented` answer means "an old server",
  every optional feature off; the adapter advertises exactly what it carries
  (batch append, persistent subscriptions to `$all`, get-info,
  replay-parked, list, multi-stream append) and the client adapts.
- **Errors.** Trailers, key `exception`, with `wrong-expected-version`,
  `stream-not-found`, `stream-deleted`, `access-denied`,
  `maximum-append-size-exceeded`, and `not-leader` with `leader-endpoint-host`
  and `-port`: a one-to-one map from `NightingaleErrors`, the redirect to a
  persistent subscription's owner included. An append's wrong expected version
  is a `oneof` in the response, not a status.
- **Shapes.** UUIDs as two 64-bit halves or a string, the byte order to be
  matched exactly; positions as commit-and-prepare pairs, both our one
  sequence; revisions 0-based; a metadata map carrying `type`,
  `content-type` and `created` in ticks; Basic credentials in
  `authorization`, as ours; `connection-name` and `requires-leader` headers
  read and ignored.
- **Index reads.** The reference's secondary indexes, `$idx-all`,
  `$idx-ce-<category>` and `$idx-et-<type>`, are not streams a client reads by
  name: a read or a catch-up subscription of `$all` whose filter is a stream
  prefix naming exactly one index is served from the index instead of the log,
  in `$all` positions, and the reference's persistent subscriptions have no
  such path, so a subscription filtered that way matches nothing there.
  `$idx-all` holds the events of non-system streams whose type is not a system
  one. The adapter maps the filter to a stream: `$idx-all` to `$de`,
  `$idx-ce-<category>` to `$ce-<category>` and `$idx-et-<type>` to
  `$et-<type>`, read by position, a subscription's filter included, so the
  reference's gap is not reproduced. The `$idx-` filter stays the adapter's:
  the gateway's own contract names the streams.
- **Event numbers.** A reference record's `EventNumber` is its revision in
  its own stream, never a position; positions are the log's. A `$ce-` or
  `$et-` stream holds link events with revisions of their own, dense, and a
  client reading one is on the link: `OriginalEventNumber`, the number a
  stream subscription checkpoints with, is the link's revision, the
  gateway's ordinal, while the resolved event's `EventNumber` is its
  revision in its own stream. So the adapter serves `$ce-` and `$et-` under
  ordinal numbering, the ordinal as the link's revision. On a store without
  ordinals it serves positions in its place: they only increase, so a
  checkpoint still resumes, but two of them subtracted are no count, a
  variance to write when the adapter ships. The core's own client gets its
  one number per record differently, if ever (`UNSUPPORTED.md`, *A record's
  locus*).
- **Deletes and metadata.** `Reset` and `Delete` map one call each
  (`VARIANCES.md`, *Reset, archive and delete*); the gateway's `Archive` has
  no reference call to map. That client reads metadata as the
  last event of `$$<stream>` and its parser throws on a negative `$tb`, so
  the adapter translates the stored reset mark on every `$$` page it serves:
  on the last metadata event, `$tb` at its largest while the mark is beyond
  the stream's last revision and the mark itself once an append has reached
  it, what the reference's delete and un-delete events hold; on an earlier
  event, always the largest, what the reference held there. The stream's last
  revision comes from the first statement of the `$$` read, the one that
  finds the head, so the page and the revision are one moment's view; the
  store then needs a read of a metadata stream that returns it, built with
  the adapter. A reset of a stream with metadata but no events is served as
  the cleared metadata it is here.
- **Bodies.** A reference event has one body, and its `content-type` says
  which: `application/json` appends JSON data, `application/octet-stream`
  binary data alone, stored with the `{}` placeholder. A read serves one
  body by the store's own rule for telling a binary event from a JSON one:
  the binary data, as `application/octet-stream`, when the JSON is the `{}`
  placeholder, and the JSON otherwise, so an event of the gateway's own with
  both bodies shows a reference client its JSON. That rule needs nothing
  stored. A writer that wants a reference client to see the binary data of
  an event whose JSON is real would need a marker, booked under the name
  `$primaryDataSlot`, a metadata key of `json` or `binary`, `json` when
  absent, and written only when someone needs it.
- **Listings and correlations.** `$bc-`, `$streams` and `$category-` are
  served as they are; a reference client reads links, so `$streams` serves
  each stream's first event as the resolved link, and `$category-` builds a
  `$@` event per stream from the first event, its body the stream's name.
  The category rule is the gateway's, which a reference client sees too
  (`VARIANCES.md`, *A name without a hyphen is its own category*). Their numbers
  are the link revisions a reference client counts on a store with
  ordinals, and positions on one without, the same variance as `$ce-` there.
- **Multi-stream appends.** The v2 `AppendSession` maps onto
  `AppendToStreams` one stream a request, reporting the first conflict of
  the list as the reference does, and `STREAM_ALREADY_IN_APPEND_SESSION` for
  a stream named twice. `AppendRecords` maps by grouping its records per
  stream, in the order the streams first appear, each stream expecting any
  revision; a check on a stream written becomes its expected state, any
  other a check, and every violation is reported by its check's index. A
  record's typed properties become the event's JSON metadata, and a record
  of `$$<stream>` a metadata set, parsed as the reference's metadata. The
  reference's deleted and tombstoned check states map onto a reset and a
  deleted stream; its byte limits on a record and a transaction have no
  counterpart beside the event count.
- **Subscription nacks.** The reference client's `Stop` is served as the
  consumer leaving (`VARIANCES.md`, *A persistent subscription's nack has no
  Stop*).
- **Not carried, answered `Unimplemented` until the core has them:**
  projections, operations such as scavenge, and user management beyond what
  the credentials table covers. The client refuses what the feature table
  does not advertise rather than degrading.
- **Tenancy.** The KurrentDB client knows no tenant: a host binds the adapter
  to one tenant, or the credential carries it, which the gateway already
  does: a credential bound to a tenant that names none works in its own.
  `$all` is then the tenant's, which on a store keeping many tenants on the
  shared sequence wants *One tenant's `$all` by index* below, or partitioning
  by tenant.
- **Testing.** The official client package against this server, the client's
  checkout as the reference for behaviour; its own test suite is the
  conformance suite where it can run against another server.
- **Size.** Streams, reads and catch-up subscriptions are a mapping, since
  the shapes were mirrored from the start; persistent subscriptions, a duplex
  of acknowledgements with KurrentDB's settings, are the largest part;
  features, gossip and errors are small.

## Stream metadata

Metadata is stored, set, read back and applied to reads (`VARIANCES.md`,
*Stream metadata keeps its history and refuses what it cannot honour*;
`DESIGN.md`, seam 7). What is left:

- **Physical removal** of the events metadata hides, the analogue of the
  reference's scavenge, is a maintenance job and a slice of its own; whether
  the store can delete a stream's events below a version, or that is a
  request in `UPSTREAM.md`, is the first thing it finds out. Until then a
  stream long past its `$maxAge` reads its expired rows on every forwards
  read from the start (`UNSUPPORTED.md`, *An index for `$maxAge`*).
- **`$acl`** waits on the authentication that is left (above).

## A registry of stores

The shape that holds database per tenant (`UNSUPPORTED.md`) and today's layout
as its two corners is a registry of **stores**, with tenants placed into them:
one store with many conjoined tenants is what runs today, one store per tenant
is the other corner, and several stores with several tenants each is the mix.
A store is exactly the unit the composition root serves now — one database
and its read-only secondary, one tail, one sequencer lease, one set of gateway
tables, one registry of running subscriptions, one marker row — so the work
is to instantiate that unit per store, keyed by a store id and activated on
first use, and to give the tenant registry a store column. Positions, `$all`,
the wildcard, ordinals and persistent subscriptions are coherent within a
store and meaningless across stores, which the features call says per tenant.
A store carries a backend kind, so stores on SQL Server and on PostgreSQL mix
behind one gateway once the Marten backend exists; a backend is admitted by
what the store port demands — an append-only total order per store, atomic
multi-event appends with the per-stream revision check, positions the tails
can follow and a horizon to judge their gaps by, and a lease — and a
database without a sequence of its own brings one, as the ordinal sequencer
already does.

Three decisions are settled now so that they do not move later. The registry
is **driven by `appsettings` first**: stores are declared in configuration,
not registered at runtime, until registration at runtime is wanted and
mature; the registry row then exists already, with the same columns. A store
row holds **its connection as a name or as a sealed value**, never as plain
text: a name the host resolves through its configuration or a vault
provider at activation, as the pepper is resolved, or the string sealed
under the master key (*The control plane, and what configuration holds*,
below), so a copy of the table alone reaches no store. And the gateway's own tables
are a **control plane with a connection string of their own, defaulting to
the store's**, so a single-store deployment keeps today's layout and a
multi-store one points the control plane elsewhere without a change of shape;
the tenant and store refresh is the cadence `TenantRefresher` already runs. A
tenant moving between stores is an export and an import with positions
renumbered, never a transparent feature.

## The control plane, and what configuration holds

The gateway is to work as a platform over its stores, and the database of
its own tables is the centre of it: the control plane the registry above
gives a connection string of its own. Decided so far, in the order it is
built: the key, the store's row, the composition, the packages.

- **The line between configuration and the database.** Configuration holds
  what a process needs before it can reach the control plane: for the
  control plane itself its database's connection string, which is
  therefore always configuration, and for an instance of the data plane
  apart from it the control plane's address and how it joins (*Two planes,
  and what passes between them*, below); what is secret, the key below,
  the pepper and the built-in administrator's password, all three the
  control plane's; and what is about the one instance, its address, its
  timeouts and its polling. The
  database holds what every instance must agree on and what changes while
  the system runs. Between them is what configuration states once and the
  database owns after, refused when a later start contradicts it: the
  store's shape today (`DESIGN.md`, seam 3). A new setting is placed by
  that rule and not by where its author found room.
- **Policy is on the wrong side today, and where it goes is not decided.**
  Whether calls are authenticated, the deletion level, the events an append
  may carry, the lockout, the shortest password, the hash's iterations and
  whether the sequencer runs are read from each instance's configuration
  and recorded nowhere, so two instances of one store can enforce different
  rules. Either the database is their authority, set through the management
  calls and read on the tenant refresh's cadence, with configuration their
  first values; or they stay configuration, and the database records them
  and refuses an instance that disagrees (`TODO.md`). The two planes below
  leave little of the second: an instance that reads no table of the
  control plane's is told its policy with the rest of what it is sent.
- **The built-in administrator stays configuration**, as the account that
  gets back in when every credential is lost, off once an administrator
  exists in the database. Whether a first start writes one there from
  configuration goes with the decision above.
- **A master key, built before anything needs it**, so that what is hard
  about it is found early. It is the gateway's own code on the platform's
  primitives, with no key ring of a library's to store and share between
  instances. The control plane's configuration holds a list of keys, each
  with an id, one of them active, the others kept so that what they sealed still opens. A key
  for each purpose is derived from it (HKDF, the purpose as the label), so
  the key that seals one kind of value seals no other. A value is sealed
  with AES-256-GCM and is stored with a format version, the key's id and
  its nonce; the table, the column and the row's id are its associated
  data, so a sealed value copied to another row does not open. The control
  plane holds one sealed value that every start of it opens, so a process
  with the wrong key is refused as it starts, by name, and not at its first use
  of a secret. New values take the active key, and a management call seals
  the old ones again. The pepper is left as it is: deriving it from the key
  would undo every stored hash.
- **A store's connection is one of two kinds**, a kind and a value in its
  row: a name, resolved through the host's configuration, which is the
  settings file, the environment or a vault provider, as the host chose; or
  the connection string itself, sealed under the master key, for a store
  registered through a management call with nothing put in any instance's
  configuration. A name that an instance cannot resolve, or a value it
  cannot open, makes that store unavailable on that instance and says why;
  it does not fail the instance.
- **The host registers the least it can**: the gateway from its
  configuration, the backends it has, and the endpoints. What serves a
  store, its document store, tails, sequencer and schema, is no longer a
  set of singletons in the host's container, which is what holds a process
  to one store today. The registry activates a store on first use as a unit
  with a container of its own, filled by its backend, since a store
  provider's own registration takes a service collection and the backend's
  registrations move into it as they are; the unit is disposed with its
  container. The host's container keeps what is shared: the options,
  logging, the clock, the control plane, the managers and the registry.
- **A backend is a package of its own**, so that a host on one database
  carries no other's driver and each store provider is upgraded on its own
  (`docs/rules/store-upgrades.md`). Each registers a provider under a name,
  a store's row names its provider, and the registry matches the two: what
  can be loaded is what the host registered, found by no scan of
  assemblies. A store whose provider this process has not registered is
  unavailable here, as one whose connection does not resolve is.
- **The control plane's migrations go by database, not by store
  provider.** They are in the Polecat backend today because it is the one
  backend on the one database. A control plane on SQL Server may list a
  store on PostgreSQL, so its migrations belong with the database's part of
  a backend, the same line a backend is split along (*Marten backend*,
  below).
- **What it takes from Kubernetes, and what it leaves.** The ideas fit and
  several are here already: the control plane apart from the data plane; a
  lease for what runs in one place (`DESIGN.md`, seam 5); instances that
  read the state on a cadence and bring themselves in line, with no push
  between them; a tenant as the scope a credential is bound to. Taken as
  the rest is built: what an object should be kept apart from what each
  instance observed of it, as a persistent subscription's settings and its
  live columns are; a condition with a reason, for a store unavailable on
  an instance; a secret by name or held sealed, with keys listed by id and
  the first active, which is its encryption at rest; a delete as a mark, a
  loop that cleans up and then the removal, for a tenant (*Deleting a
  tenant*, below); a version on every managed row, so two administrators'
  changes conflict and neither is lost; a registry of instances with their
  heartbeats; and a driver named by the object that needs it, which is the
  provider above. Left: one generic interface for every kind of object and
  kinds defined at runtime, since the kinds here are few and fixed and a
  table and a manager each is simpler; watches, which a SQL database has no
  cheap form of and rare changes do not need; a scheduler, since a tenant
  is placed for life (`GLOSSARY.md`); and controllers as processes of their
  own, the loops being the server's.

## Two planes, and what passes between them

The system is two tiers (`GLOSSARY.md`): the control plane, a database and
the calls that work on it, and the data plane, the journals and what serves
them. The data plane never reads the control plane's database. What follows
is the shape; one binary serves both planes until the last step, and a
deployment of one binary configures none of what passes between them.

- **A journal carries all that its own work needs.** The ordinal links, the
  sequencer's progress and the sequence heads are beside the events
  already. The persistent subscriptions, their parked events and outbox and
  the leases go there too, a checkpoint being a position in that journal.
  The control plane holds what spans stores: the stores, the tenants and
  where each is placed, the credentials, the policy, the check of the key
  and the registry of instances. So the gateway's one model becomes two, a
  control plane's and a journal's; the one foreign key that ties two tables
  of today's model across anything, a credential's to its tenant, has both
  ends in the control plane. A store's properties are the journal's, and
  the default tenant's row, written today in their transaction
  (`DESIGN.md`, seam 3), is then written apart.
- **The control plane is on the path of no append, read or subscription.**
  An instance learns what it serves when it starts and as it changes, and
  serves from what it holds, as the tenant directory and the verified
  credentials are held today.
- **Without the control plane a running instance goes on, and nothing
  changes**: no tenant is added and no password set until it is back. Two
  limits. What an instance holds is served for a bounded time and refused
  after, so that a credential or a tenant disabled during the outage does
  not work on for as long as it lasts; the bound is a setting, not yet
  chosen. And an instance does not start without the control plane: to do
  so it would keep what it was sent on its own disk, secrets among it.
- **One thing is copied down: who a journal is.** A journal records the
  store it belongs to, so a store's row that points at another's database
  is refused. Everything else has one home, since two copies come apart.
- **A port first, a wire later.** What the data plane asks of the control
  plane is a port. Its first implementation is in the process and reads the
  database; a test holds the data plane to the port, as
  `ProtocolServiceTests` holds a service to its managers, so nothing of the
  data plane takes the control plane's context. The managers divide the
  same way and move no rule: `TenantManager` and `CredentialManager` are
  the control plane's, `StreamManager` and `PersistentSubscriptionManager`
  the data plane's.
- **The wire is a stream the instance opens**, as a proxy takes its
  configuration from its control plane: the instance connects with an
  identity of its own, is sent what that identity may see, a snapshot with
  a version and then the changes, and keeps the last it took. The control
  plane needs no route to an instance and never dials one. Set aside: the
  control plane writing each journal's share into the journal's own
  database, which would let an instance start alone, and would put the
  credentials' hashes in every journal and give the control plane a login
  that writes to every store.
- **The master key is then the control plane's alone.** It opens a sealed
  connection and sends it, over TLS, to an instance that serves that store,
  so an instance that is taken over gives up its own stores and no key. A
  connection held as a name is resolved by the instance, in its own
  configuration, and is never sent at all.
- **An instance joins with a token and is known by a key.** An
  administrator asks the control plane for a token, short-lived and good
  once. The instance starts with the control plane's address and the
  token, makes a key pair, and registers the public half, which the
  registry of instances keeps. After that it signs a short-lived assertion
  for each connection. Nothing expires of itself, so nothing is rotated; an
  instance is put out by deleting its row and let in again by joining. The
  control plane holds no secret of an instance's, so a copy of its database
  passes for none. No authority issues certificates and none is run. The
  signature is one the platform has without a package, to be confirmed
  before it is chosen.
- **The transport is ordinary TLS**, a server's certificate on the control
  plane as on any endpoint, the host's to provide. For a network of its own
  with a certificate no authority signed, the token carries that
  certificate's fingerprint and the instance trusts that server and no
  other.
- **Three who call, one way of trusting.** A client to the data plane:
  Basic today, later a token the control plane signs and an instance checks
  with a public key (*Authentication: what is left*). An administrator to
  the control plane: the same credentials and tokens. An instance to the
  control plane: the join and the key above. The control plane's signing
  keys are listed by id as the master key's are, and an instance is given
  the public halves when it joins.
- **A credential is checked by the control plane until tokens are built.**
  An instance asks it about a name and password it has not verified
  lately, so the hashes never leave, and the counting of wrong passwords
  stays where the rows are. The price is the control plane on the path of
  a first sign-in, which tokens remove.
- **Later, where a platform vouches for what runs on it**, its identity is a
  second way to join, with no token to hand out.

## One tenant's `$all` by index

On a store that keeps its tenants on the shared sequence, a tenant's `$all`
is a range of the clustered position with the tenant checked on every row
read, since the store has no index of tenant and position: a catch-up reads
every tenant's rows to return one tenant's, a hundred for one on a store of a
hundred tenants of a size. The live tail is short and does not notice;
replaying history does. Partitioning by tenant avoids it, a sequence per
tenant clustered on its own, at the price of the wildcard read across
tenants. The other way, decided so nothing here is re-derived:

- **The index.** `ix_pc_events_tenant_seq` on tenant and position, filtered
  on the archived flag like the gateway's other indexes, with `is_system`
  included: a computed column, whether the type begins with `$`, added with
  the index. The column is not persisted, so no row is
  rewritten to add it, only the index built; that a column computed and not
  persisted can be included in a filtered index is checked on a real server
  first, the category column of `ix_pc_events_category_seq` being persisted.
- **One lookup per event, as in the reference.** A tenant's `$all` is a seek
  on tenant and position, in position order so a page stops early, with a
  lookup of each row's body in the clustered index. The reference's own index
  reads cost the same, positions from the index and then a read of each
  record. A tenant's `$de` checks the included flag on the index entry before
  the lookup, so a system event costs a skipped entry, never a row.
- **The reader chooses the path, not the optimizer.** For a tenant that is
  the whole store the clustered range is the cheaper, and a plan cached for a
  small tenant and reused for a large one, or the reverse, picks wrong. So
  the index serves a tenant's scope, and the clustered range the default
  scope and the read across all tenants.
- **Only where it pays.** A store that keeps tenants on the shared sequence;
  partitioned by tenant, the clustered key already leads with the tenant, and
  a store of one tenant needs neither. Added to an existing store, it is an
  index build over the whole table, which *Online and resumable index builds*
  takes care of.
- **Later, if a store asks.** Where system events are many, the flag can be a
  key column instead, tenant, flag and position, so `$de` seeks past them. It
  would be an index of its own beside this one, since `$all` needs one range
  in position order and the flag in the key splits it in two, and so a store
  setting the reader reads, since the reader chooses its path itself. Until a
  store asks, the included flag serves both streams.

## Range partitioning of the events table

The store partitions events by tenant or by the archived flag only, and adds
the partition column to its unique stream-and-version index when it does. A
sliding window by sequence, for an events table too large to manage whole,
is not a store feature, so it would be ours to add through the patched
schema: a partition function on `seq_id` with a new range switched in ahead
of the head and old ranges switched out to archive. It forces the sequence
into the stream-and-version unique index, as every aligned unique index must
carry the partition column, which leaves per-stream version uniqueness to
the store's own commit-time check rather than the index. It would be a fourth
value of `Nightingale:Store:Partitioning`, fixed at initialization and
exclusive with the others, since a table has one partition scheme. Built when
sizing demands it.

## The PostgreSQL horizon

The Marten backend's sequence heads, and so its ordinals, which are links on
both backends (`DESIGN.md`, seam 6), need a horizon of its own: no
transaction of this database still in progress whose id is below the
snapshot's `xmax` at the marker, from `pg_snapshot_xip(pg_current_snapshot())`,
each id mapped to its database through the lock every id holder takes on its
own id in `pg_locks` and that session's database in `pg_stat_activity`, and no
prepared transaction of this database, from `pg_prepared_xacts`; the gateway's
own sessions left out. Every role may read all of it, so the backend needs no
grant. The backend appends in Marten's quick mode, which writes or locks the
stream's row before it takes a position for a new stream or an append that
checks the version, so its transaction has an id first; a plain append to an
existing stream takes its position a statement before its first write, inside
one function call, which a minimum age of a second covers, or none at all if
the backend's append locks the stream's row first. Marten's rich append mode
is not supported (`UNSUPPORTED.md`). What Marten's own detector learned, a
cluster's transaction ids counted for one database, the daemon's own lock
session holding a gap for good, applies to this query as written.

## Adopting ordinals on a store initialized without them

The events table is the same with ordinals and without, so adopting them is
the sequencer numbering from position 0 into the links while the store is
served, and saying how far behind it is until it catches up. Refused today,
since `Nightingale:Store:AssignOrdinals` is fixed when the store is
initialized; built when a store needs it.

## Pruning links whose events are gone

A link outlives its event: a stream deleted, the store's hard delete, leaves
its events' links behind as holes a read skips, and they count in a virtual
stream's bounds, as link events to deleted events do in the reference until
a scavenge. A maintenance pass can remove them, an anti-join of the links
against the events, a range of positions at a time and throttled, with one
rule: the highest link of every key stays, because the sequencer finds a
key's next ordinal from it, and removing it would hand that ordinal out again.
Everything below it may go, and the stream's first ordinal then moves up, as
the reference's does after a scavenge. An archived event keeps its row, so
its link stays. Not until a store's links are worth the space.

## Workers per store partition

A journal has one tail per instance and one ordinal sequencer, each serving
every store partition in it, the shared sequence or each tenant's under
partitioning by tenant (`DESIGN.md`, seams 4 and 6). The partition is already
the unit of everything they keep, a head, a checkpoint, a progress row and a
fault each, so running a worker per partition is a step rather than a
redesign: a lease per partition (`ordinals:<tenant>`), a host per partition,
and looks that do not wait on one another.

What it buys is latency, and settings of a partition's own:

- a look blocked behind one tenant's open append, under locking reads, no
  longer delays another tenant's head; a long batch for one tenant no longer
  delays another's numbering; and leases per partition spread the numbering
  across instances;
- each partition may have its own polling interval, batch size and lease
  duration, and its own sequencer switch, so a lazy tenant runs slowly
  without slowing the others;
- one database can serve several tenants cheaply where a deployment, a
  development environment above all, wants one tenant's mess to leave the
  others working.

What it does not buy is isolation from the database: the partitions of one
journal share its log, its lock manager and its backups, so
a failure there stalls them all whatever the number of workers. That is
database per tenant, a journal each, under the store hierarchy. Built when one
busy tenant delays the others, or a deployment asks for a partition's own
settings.

### A partition horizon on PostgreSQL

SQL Server's partition horizon is built (`DESIGN.md`, seam 4). On PostgreSQL
each partition is a table of its own, and `pg_locks` names it and is readable
by every role: a partition's horizon is the in-progress transactions of this
database that hold a lock on either of its tables, the events table's or the
streams table's, the same argument, since an append writes its stream's row
before it draws a position. Built with the Marten backend.

## Scrubs

A re-check of a range for events without a type link, an anti-join of the
events against the links, for where the head can be wrong: the best-effort
strategy (`DESIGN.md`, seam 4), and a writer no horizon sees, as Marten's rich
append mode. Three, by
window and meaning, each numbering what it finds with the next ordinal of its
keys, so by ordinal a late event follows what was appended after it:

- a light guardrail every few minutes over the last quarter of an hour, a
  finding logged and counted; opt-in;
- a daily scrub over the last day, throttled, a finding an alert; opt-in;
- a manual scrub from the host, `--scrub-ordinals` over any range of positions
  or from a date, found by a binary search over positions reading each probe's
  timestamp, for an operator who wants the whole store proven.

What they cost, measured in a prototype on both databases over a million
events, on a held connection: the check of a range at some 2 to 4 µs a
position on SQL Server and 8 on PostgreSQL, so the guardrail over a quarter of
an hour at a thousand events a second is seconds, and the daily scrub
minutes. Under the transaction horizon they find nothing by construction, so
none is built yet.

## Virtual streams in `$streams`

The reference lists its link streams in `$streams`, since each has an event
0. The gateway's virtual streams have no first event of their own, but the
sequencer knows when a key gets its ordinal 0: that event begins `$ce-x`,
`$et-x` or `$bc-x`, and a link with the virtual stream's name could list it,
the same event then appearing once as its stream's start and once as the
virtual stream's, as the reference's resolved links show. Under ordinals
only, since finding a key's first event without the sequencer is a lookup a
row.

## A listing of categories

The reference has no stream that lists its categories: a client that wants
them writes a projection of its own. The gateway could serve one,
`$categories`, holding each category once, as the first event of its first
stream, which is what a reader of the categories wants: the name, and when
the category began. It is the gateway's own, with nothing in the reference
for the adapter to map to it.

By position it needs no new index. `ix_pc_events_category_starts` is ordered
by tenant, category and position, so each category's first row is one seek,
the next category the next seek past it, a skip scan written as a recursive
query; the categories are few, tens or hundreds where streams are millions,
so a page, its bounds and its count are a seek a category, sorted by
position in the statement. Live, the router asks only of an event that
begins a stream, and only while `$categories` is followed, whether its
category had a stream before it: one more seek of the same index.

Under ordinals it is cheaper still. A category's first stream is the event
the sequencer numbers 0 in `$category-x`, so `$categories` is the links of
that type at ordinal 0, an index on them filtered to that ordinal, and the
numbers of `$categories` itself are one more type of link, the next number,
6, filled in the same batch: the way to build it on a store with ordinals,
by position the way on one without. Not until someone asks for it.

## Separator characters, chosen at initialization

The category rule is one, a hyphen. A store could choose its separator
character, or the last separator rather than the first, as the reference's
projection is configured, fixed at initialization like the other store
settings, the column's expression and the rule in process changed together
and held to each other by a test. Not until someone names streams another
way and asks.

## Recategorizing a store

A store's category rule changed after the fact: rebuild the computed column
and every category index, clear the category ordinals and let the sequencer
number them again, as the ordinal backfill does; checkpoints by position
survive, those by category ordinal do not. An offline host command, if a
store ever needs it.

## An append statement of our own

The store writes an append in two round trips, a read of the stream's
version and then its batch, and the binary data adds a third. One statement
of the gateway's own, the stream's version checked and the events inserted
from one table-valued parameter, would be one round trip, carry the binary
data in the insert, fill the category from any rule in process rather than a
computed column, and take more than the store's limit of events in one
append. The price is owning what the store does best and what the gateway's
rule leaves to it (`DESIGN.md`, *The seams*): the version check and the
race for a new stream, every column the store expects with its meaning, the
per-tenant sequences of a store partitioned by tenant, and a second statement
for the second store. Taken only on evidence: an append's round trip
measured to matter, or appends larger than the limit asked for.

## A count of events behind on `$all`

A subscription that falls behind is told by how many events, for consumers
that alert on an absolute number rather than a growing lag (`VARIANCES.md`,
*Subscriptions report the head and a count when behind*). It is a count on a
plain stream, by its revisions; on a virtual stream read by position, where
the server counts the range in the category or type index; and by ordinal,
where it is a subtraction, holes included. On `$all` it is the difference of
positions, which counts every position between the subscriber and the head:
those no event took, and on a sequence tenants share, the other tenants'.
What is left is a count there, of the tenant's own events in the range, which
wants the index *One tenant's `$all` by index* above describes before it is
cheap.

## Resubscription after a dropped connection

A subscription ends with an exception when its connection drops, and the
consumer subscribes again from the position after the last event it handled;
that is what the reference client leaves to the application too. A client
option that resubscribes on its own, with backoff and from the last delivered
position, so a consumer sees one unbroken enumeration across reconnects.

## Moving a persistent subscription's position

A subscription's start and its numbering are fixed when it is created, and an
update changes its tunables only (`VARIANCES.md`, *Updating a persistent
subscription changes its tunables, not where it stands*). Moving a
subscription in place, back to replay a stretch or forward to skip one, is
wanted and parked: it has to say what becomes of the parked messages and the
outbox on either side of the new position, of events in flight, and of a
checkpoint that would then move backwards, and whether it may happen while a
consumer is connected.

## A relay inside the cluster

An instance asked for a subscription another runs refuses with the owner's
address, and the client goes there itself (`VARIANCES.md`, *A persistent
subscription's info comes from its own instance, and a listing from the
store*). That needs clients to reach each instance directly, which holds
inside one network. A client that can reach one load-balanced address only
would need the instance it reached to open the same call to the owner and
relay both directions, one hop, with a header that stops a second hop. It sits
on the same lease-carried address and adds nothing to the store; built only if
such a client appears.

## Larger appends, at the host's choice

An append carries as many events as its caller sends, unless the host sets a
limit on their number (`VARIANCES.md`). To be decided before anything here
is built: whether the limits are tuned, with a limit in bytes beside the
count, or the count is removed and an append is bounded only by what the
server can hold. A limit that adapts to the memory there is would be the
useful one and is the complicated one; a fixed one may still be wanted for a
reason of the business. Two things a host could be allowed to turn on, both only if the
store offers the means, since the gateway never writes the store's event
tables itself to get round it:

- **Paging on the server.** The store writes an append in as many commands
  as it needs inside its one transaction, since Polecat 5.48, so a host can
  already raise the limit past what one command holds and the append stays
  atomic. It is still received whole: memory grows with it, and the
  transaction with it, so a limit in bytes beside the count is what is left
  to build before a much higher limit is offered as safe.
- **Streaming.** Written as it arrives, so memory stays flat. The transaction
  is then open for as long as the client takes, and the head, live delivery
  and numbering wait behind it; only for a host that can vouch for the link
  between client and server, and with an answer for a client that stops
  half-way, which has to be given up on promptly for everyone else's sake.

## Deferred delivery

A retry with a delay, or a nack that says later: an outbox row with a due time
in the future, which the outbox already has the column for, and a timer in the
persistent subscription's loop. Parked messages and the outbox are otherwise
done (`VARIANCES.md`, *Parked messages are rows: listed, replayed and skipped
by number*; `DESIGN.md`, seam 5).

## More reads from the read-only connection

Beyond the pages of `$all` and of the virtual streams by position, and the
bounded reads of plain streams a host moves there (`DESIGN.md`, seam 8):

- **Reads by ordinal.** The numbered rows a secondary holds are a prefix of
  the primary's, so a full page from it is the primary's page; what is
  missing is the cheap way to know a reader is at the head and skip the
  secondary, which the position reads get from the mark. The sequencer's
  progress row, replicated like the mark, is that signal.
- **Heads and counts.** A virtual stream's bounds and the fell-behind count
  are index seeks and stay on the main connection; each could move when its
  head is at or below the secondary's mark.
- **A subscription that follows the secondary.** Live delivery follows the
  primary's tail. A host with a secondary far stronger than its primary may
  prefer subscriptions that never touch the primary, at the price of the
  secondary's lag on every event: a tail over the secondary's mark, chosen
  per host.
- **A measurement.** None of it has run against an availability group. The
  gain to measure is a from-start replay's effect on append latency with the
  read-only connection on and off, and what a stronger secondary does for
  read throughput.

## Schema work off the start path

Today the schema is dealt with before the server serves: `Nightingale:SchemaMode`
says what a start may do, and a start that cannot bring the database to what
the server expects fails. The shape wanted later: schema work that does not
block the server. A `SchemaErrorAction` with two values, fail the start as now,
or disable, where disable puts the store in a *disabled* state, a state of the
store unit *A registry of stores* above describes: the management
calls answer, the health endpoint says why, the operations that need nothing
of what is missing still work, and the store is enabled once the schema is
brought up to date, by a pipeline or by an operator. Migrations themselves
then run beside the server rather than ahead of it. One more piece belongs
with it: `--schema-script <file>`, the delta the server would apply as one
reviewable file, the event store's statements and the gateway's idempotent
migration script in apply order, for the change too large to run at startup
at all, an index over a very large events table say, which a database
administrator runs by hand, the server accepting whatever matches its
definition. How such an index is built without blocking the table is the
next entry's.

## Online and resumable index builds

An index built over a large events table holds the table's schema lock for
the whole build unless it is built online, and an online build that is
stopped starts over unless it is resumable. The schema library writes plain
index statements on SQL Server, where its PostgreSQL side has a concurrent
option (`UPSTREAM.md`). Rather than wait for it, or rewrite the text it
writes, the gateway takes the events table's indexes out of the library's
hands and applies them itself. The shape, decided so nothing here is
re-derived:

- **Every index of `pc_events`, the store's and the gateway's.** The
  definitions stay where they are made: the store's come from its own feature
  and the gateway's from the patched one, rebuilt on every build, so an
  upgrade of the store that changes an index still shows as a difference.
  The patched feature moves them off the table definition and names each one
  ignored (`IgnoreIndex`, which the schema library honours on SQL Server from
  9.27, and which refuses a name the table still defines, so it is a move, not
  a mark); the library then neither creates, compares nor drops them, and
  manages the columns, the key and the partitioning as before.
- **The comparison is the gateway's, on the library's own terms.** The table
  as it is comes from the library's `FetchExistingAsync`, and each definition
  is held against the index of its name with the library's `Matches`, the
  canonical comparison the library itself uses, so it is exactly as strict: a
  definition with no index is one to create, one whose index differs is one to
  rebuild, and an index no definition names is one to drop, as the library
  drops it today. Nothing is parsed: the statements are written from the
  definitions, which carry the columns, uniqueness, included columns and
  filter.
- **The order is the whole difficulty.** A column an index uses cannot be
  dropped or altered while the index stands, and an index cannot be built on a
  column that is not there yet. So an apply runs in three steps around the
  library's batches for the table: first, the indexes to drop, and every index
  that uses a column the library is about to drop or alter, read from the
  difference between the table's columns as defined and as fetched; then the
  library's batches; then the indexes to create, and the ones to rebuild, as a
  create with `DROP_EXISTING = ON` where the old index still stands, so it
  serves until the new one is built, and a plain create where the first step
  dropped it. Every combination is held by an integration test against a real
  server: an index on a column added in the same apply, one on a column
  dropped, one on a column whose type changes, a changed filter, a changed
  uniqueness, an index renamed, an extra index, and each of those on a table
  partitioned by tenant and by the archived flag.
- **Online and resumable where the edition has them.** A create carries
  `WITH (ONLINE = ON, RESUMABLE = ON)` on Enterprise, Developer and Azure SQL,
  `SERVERPROPERTY('EngineEdition')` 3, 5 or 8, and runs offline elsewhere. On
  a partitioned table SQL Server aligns the index with the table's scheme by
  itself, so no `ON` clause is written. The script `--schema-script` exports
  makes the choice in the statement itself, as dynamic SQL, since it runs on a
  server the gateway has not seen.
- **The lock wait inside the statement.** An online build still takes the
  table's schema lock briefly at its start and its end, so
  `Nightingale:SchemaLockWaitTimeout` applies to it (`DESIGN.md`, seam 3). An
  online statement carries its
  own low-priority wait from the same setting, `WAIT_AT_LOW_PRIORITY
  (MAX_DURATION = …, ABORT_AFTER_WAIT = SELF)`, which waits without holding
  anyone up; its duration counts whole minutes, and which versions accept it
  on a create rather than a rebuild is to be checked against the servers the
  gateway supports when the slice starts.
- **A paused build is not a missing index.** A resumable build that was
  stopped leaves its index in the catalog, disabled, with a row in
  `sys.index_resumable_operations`; read as missing, it would be built again
  over the paused one. While such a row exists for the table, an apply refuses
  and names it, and the operator resumes or aborts it.
- **What the gateway then owns.** The library's creation script no longer
  holds the indexes, so initialization creates them after the table,
  `--export-schema` writes them, the approved schema snapshot holds them, the
  hash of the creation script that fast boot trusts covers the definitions,
  and the schema report lists the indexes to create, rebuild or drop beside
  the library's difference. Online and resumable are how an index is built,
  not what it is, so nothing of them is in the catalog afterwards and a store
  built that way compares as current.

What it does not cover: adding a column to a large table, the persisted
category column of a store taking ordinals later say, is a change to every
row, online or not, and stays a change to run by hand.

## Regular-expression filters in the database

If post-filtering pages by regular expression proves too slow, SQL Server 2025's
regular-expression functions can move the filter into the query.

## Marten backend

The same gateway over Marten on PostgreSQL. The event wrapper, the feed
abstraction and the tails are backend-neutral by design; the wake-up
(PostgreSQL has notifications) is a backend's own. Read against Marten's
source and tried on PostgreSQL, nothing stops it, and the store is taken as it
ships:

- **No change to Marten's tables or tenancy.** Its migrations drop columns they
  do not know, and supplying a database of our own means a tenancy of our own,
  under which Marten refuses its managed tenant partitions. The category is an
  expression index on an immutable function of the stream name, which needs no
  column and is served by a seek in position order on the live partition;
  Marten's documented `IgnoreIndex` keeps its migrations off it and off the
  other indexes. The ordinals are links (`DESIGN.md`, seam 6).
- **Its placeholder rows.** After a save that fails once positions were taken,
  Marten writes a `tombstone` event in the stream `mt_tombstone` at each, so
  its high-water mark need not wait. Every read and the sequencer leave that
  stream out.
- **Checks before Marten writes.** A multi-stream append's checks run in a
  transaction of the gateway's own, which Marten's session joins
  (`SessionOptions.ForTransaction`), so a refused check never reaches its
  write. PostgreSQL has no lock on a row that does not exist: a check that a
  stream does not exist holds the name with an uncommitted placeholder row in
  `mt_streams`, inserted and deleted before the commit, which no other session
  ever sees and which makes a concurrent creation of the stream wait.
- **Bodies.** `jsonb` orders an object's keys, keeps the last of duplicate
  keys and refuses `\u0000`, where SQL Server's `json` keeps the order and the
  first duplicate. Each store's JSON rules are its own, a variance to record;
  the refusal maps to `INVALID_ARGUMENT`, and binary data keeps exact bytes on
  either.
- **The store library is nearly the same one.** Compared at Marten 10.7.0
  and the Polecat 6.5.0 the gateway runs on, by their interfaces and their
  tables and not by a run: both are built on the same version of
  JasperFx.Events, and a session's event operations are its interfaces in
  both, to which Polecat adds nothing and Marten one query the gateway has
  no use for. Every call the Polecat adapter makes is there under the same
  name: the append, the start of a stream, a stream's state, the archive,
  the hard delete (`TombstoneStream`, which an earlier Marten had not) and a
  participant in the session's transaction. "Stream already exists" and
  "stream is archived" are the shared JasperFx exceptions in both. The
  events table has the same columns for what the gateway reads, binary data
  and partitions by tenant included.
- **What differs is the database.** Of the Polecat adapter some twenty
  calls are the store library's. The rest is SQL Server's: the reads, which
  are EF Core queries on the events table and move with a second mapping;
  and the horizon, the keeping of the sequence heads, the ordinal
  sequencer, the schema's patches and the translation of the database's
  errors, which are written again for PostgreSQL (below, *The PostgreSQL
  horizon*).
- **So the adapter splits by what it is written against, when Marten is
  built and not before**: a part against JasperFx's interfaces and EF Core
  that both backends share, and a part per database. No interface of the
  gateway's own is put around a store's session, since the two already
  share one. Until then the work that pays for both is the ports made
  narrow and the rules moved above them (`TODO.md`, *Simpler code and
  clearer seams*): a rule the adapter does not hold is one a second adapter
  does not copy.
- **Not known until it runs on PostgreSQL**: whether Marten's hard delete
  and archive leave what Polecat's leave, and whether the checks can be a
  participant in Marten's transaction, as they are in Polecat's, in place
  of the transaction of the gateway's own described above.

## Deleting a tenant

A tenant is created, renamed and disabled, and never removed: a disabled
tenant keeps its events, its credentials and its persistent subscriptions,
and is enabled again as it was. A delete is wanted for the tenant made by
mistake and the one that has left for good. The shape, as for a stream's
archive and delete: the call is there, and a server refuses it unless its
host has allowed it, a setting off by default beside the deletion level
(`Nightingale:Deletion`), so that a deployment that never deletes cannot be
made to. The client then has `DeleteTenantAsync` and, for a script run more
than once, `DeleteTenantIfExistsAsync`.

Not decided: what a delete does with what the tenant holds. Its events, on a
store that keeps tenants in one table or in partitions; its credentials; its
persistent subscriptions with their checkpoints and parked messages; and
whether the tenant must be disabled first, so that nothing is writing while
it goes. It waits for a first need.

## Data from KurrentDB

An application that moves from KurrentDB brings its streams. An import reads
them from a running KurrentDB and appends them here. It waits for *KurrentDB's own protocol, as a second gRPC adapter*
above: the adapter maps a KurrentDB record onto an event and back, and the
import is that mapping run over a whole store. Nothing more is decided.

## Load testing

Nothing measures the gateway under load yet: appends, reads and
subscriptions at a rate, over a store of a size, for long enough to show
what grows. Hosted CI runners can hold a small run that catches a path
getting much slower between two commits, and little else: their hardware is
shared and changes from run to run, so a figure from one is not a figure of
the product. It waits for a first workload worth sizing, or for hardware of
our own to run it on; the measuring rules are
`agentics/rules/coding/measuring-speed.md`.

## Tracing and metrics

The server emits logs and nothing else. Wanted: a trace that follows a call
from the client through the service and the manager into the store, and
counters and timings of what the gateway does, appends, reads, events
delivered, a subscription's lag, a sequencer's distance behind the head.
OpenTelemetry is the candidate for both, through .NET's own `ActivitySource`
and `Meter`, so that a host exports to whatever it runs and the libraries
take no exporter. It waits its turn.

## Health

A host cannot ask the server whether it is fit to serve. Wanted: the two
answers an orchestrator asks for, alive and ready, over ASP.NET's health
checks, ready meaning the store answers, the schema is the one the server
expects and the tails follow; and, per store, why it is not, which *Schema
work off the start path* above already counts on. It is its own piece and
not part of tracing and metrics. It waits its turn.

## A web client, over REST

An operator's view of the gateway in a browser, streams, persistent
subscriptions with their parked messages, tenants and credentials, needs
calls a browser makes. The first rung of *Protocols beyond gRPC* above gives
them: JSON transcoding of the same proto and the same services, as REST with
an OpenAPI document. The client itself is not designed. It waits for the
client for each stream, whose shape the REST paths would follow, and is of
lower priority than what the gateway serves.

## A position that carries its kind

A number a caller reads by is a `long` today, and which number it is follows
from the call: a revision in a plain stream, a sequence position in `$all`
and in a virtual stream, an ordinal under ordinal numbering. Nothing stops a
position saved off `$all` from resuming a plain stream. The same looseness
named a stream's first and last numbers its "head", `StreamHead`, where
`GLOSSARY.md` keeps that word for the sequence head. One type settles both:
every stream read, plain or virtual, has positions, and a position says
which kind it is.

**The type.** `StreamPosition`, in Core, keeps its name and gains a kind,
`StreamPositionKind { Any = 0, Revision, Sequence, Ordinal }`:

- **`Any` is a position whose kind was not stated**; the call that takes it
  gives it the kind its stream has. It is what a caller types by hand, and
  the zero value, so `default` is `Any` at 0, the start.
- **A stated kind is checked**, by the server, which is the one place a
  stream's name is judged: one the stream does not have is refused, as an
  `ArgumentException`, and ordinals of a stream that has none as a
  `NotSupportedException`. The client holds no rule of its own. A plain
  stream has revisions, `$all` sequence positions, a virtual stream sequence
  positions or, where asked for, ordinals.
- **What the library hands back is never `Any`**: a range, a subscription's
  last, a checkpoint, a persistent subscription's start as the server holds
  it. So a position saved and resumed from is checked, and one typed by hand
  is trusted.

**Making one.**

| Wanted | Written |
|---|---|
| The stream decides | `StreamPosition.Start`, `StreamPosition.End`, `StreamPosition.From(42)` |
| A stated kind | `StreamPosition.Revision.From(42)`, `StreamPosition.Sequence.Start`, `StreamPosition.Ordinal.End` |

- `StreamPosition.Revision`, `.Sequence` and `.Ordinal` are static
  properties of a nested type, `StreamPosition.Numbering`, with `Start`,
  `End` and `From(long)`. A kind's `Start` is its position 0, and `End` is
  after its last event, never an event.
- `StreamPosition.Start` and `StreamPosition.End`, with no kind, are of a
  nested type, `StreamPosition.Boundary`, that converts implicitly to an
  `Any` position; it is reached only through those two properties, and its
  default is the start.
- Ordinal numbering is asked for by the kind, `StreamPosition.Ordinal.End`,
  and the public `Numbering` enum and every `numbering` parameter go.
  `PersistentSubscriptionSettings.Numbering` goes likewise: the kind of `Start` says it.

**Comparing.**

- **`==` and `!=` do not compile**: the type declares them obsolete as
  errors, with a message that names what to write. Two positions are asked
  about by a method, so that which question is asked is on the page.
- **`Equals` is the strict one**, kind and number, with `GetHashCode` to
  match: a position is a dictionary key, and a record that holds one keeps
  its equality. `Any` equals only `Any`.
- **`Matches(other)` is the lenient one**: the numbers are equal and the
  kinds are, or either is `Any`. It is not an equality, and is not
  transitive.
- **`IsStart` and `IsEnd`** ask whether a position is a kind's start or end,
  whichever kind.
- **`CompareTo` and the ordering operators throw across stated kinds**; a
  position of no stated kind, a bare number among them, takes the other's,
  so that `checkpoint >= 42` reads as it is meant. The end sorts after every
  position of its kind.
- **`Value` throws on the end**, which has no number: it is kept as the
  largest `long`, and arithmetic on that is a mistake that should not pass.

**A stream's range.** `StreamHead` becomes `StreamRange`, a record with a
checked constructor and no `init`, so that `with` cannot get round it:
`First`, where reading the stream begins, and `Last`, where it ends, of one
kind, which the range gives as `Kind`; neither is `Any` or an end. Neither
is promised to be an event, and `First` may be beyond `Last`: a stream whose
metadata hides every event reports that, and `$all` reports 0 and the
sequence head. A stream with no events has no range. The names are `First`
and `Last`, as the wire's, and not `Start` and `End`, which are the
positions above.

- The client's `ReadStreamResult.Head` becomes `StreamRange`, and the
  server's `StreamSlice.Head` likewise: a slice is a page of events, and
  carries the range of the stream it was read from.
- The subscription messages' `Head`, on `Confirmed`, `CaughtUp` and
  `FellBehind`, becomes `StreamLast`, a `StreamPosition?`: the same value as
  a range's `Last`, and `null`, never -1, for a stream with no events.
- "Head" then means only the sequence head, and "tail" what follows one.
  The ports `VirtualHeadAsync` and `OrdinalHeadAsync` become
  `GetVirtualStreamRangeAsync`, whose `head` parameter is the sequence head
  and is named so, and `GetOrdinalRangeAsync`.

**The wire.** Numbers stay `sint64`, and no field changes its number.

- `enum StreamPositionKind`, with `STREAM_POSITION_KIND_ANY = 0`, so a request
  that sets none is a caller that stated none; a field `stream_position_kind`
  beside each `oneof` a position starts from, in `ReadRequest` and in a
  persistent subscription's settings, in place of `numbering`.
- `StreamBounds` becomes `StreamRange` and `ReadResponse.head` `range`; the
  three `head` fields become `stream_last`, `optional`, so that an empty
  stream is a field not set.
- The `oneof` of start, end and position is already the type's shape.

**Where it stops.**

- Core, the client and the wire's conversions take the type. The server's
  ports keep `long` where a method is already of one kind, the plain
  reader, the virtual one, the ordinal one; the sequence heads, the tails
  and the sequencer deal only in sequence positions and keep `long`.
- `SubscriptionParkedNumber`, the server's own enum of which number a parked
  message is addressed by, is `StreamPositionKind` under another name, and
  goes.
- `EventRecord` keeps `Revision`, `Position` and `Ordinal` as `long`: each
  name says its kind. Which of them a read resumes by is the locus of
  `UNSUPPORTED.md`; this type is what it would be made of, as one more
  property the client sets, and it stays there until asked for.
- A persistent subscription's row keeps its start as a nullable number, null
  for the end, and its kind in `PositionKind`, by name; `Initial` is generated
  again.
- A persistent subscription's settings do not come back equal to what was
  sent: `Start` is sent as `Any` and held with its kind.

**The words.** `GLOSSARY.md`'s *Position* becomes the umbrella, a place in
a stream as read, and today's meaning becomes *sequence position*, beside
*revision* and *ordinal*; *Stream range* is added. "Position" alone stays
the sequencing's word for a sequence position, so `DESIGN.md` and
`VARIANCES.md` read as they did.

**Not decided.**

- Whether `==` and `!=` are let through again, as `Equals`, once every
  position the library hands back has its kind: the ban is there to find
  the comparisons the kinds would break, and an ordering without an
  equality reads oddly. The other way is to take the ordering operators
  away too, and leave every comparison to a method. To be settled when the
  kinds are in use, by how many comparisons real code makes.
- Whether a null check of a `StreamPosition?` must be `is null`, which the
  compiler decides where `==` is an error.

**Built so far.** The type, its kinds and its comparisons; `Next()`, which the
type had, is the next position of the same kind, in place of a caller's own `+
1`. `StreamRange`, `StreamLast`, and the wire's `range` and `stream_last`. A
stated kind checked against the stream, by the server; `stream_position_kind`
on the wire, in the requests and in the answers that open a read and a
subscription, so the client takes the kind from there; the `Numbering` enum
and every `numbering` parameter gone, a persistent subscription's among them.

The persistent subscription's column is `PositionKind` after all, the kind
every position of the row is, with `Initial` generated again;
`SubscriptionParkedNumber` is gone; and `GLOSSARY.md` has *Position* as the
umbrella and *Sequence position* beside it. `DESIGN.md` and `VARIANCES.md` are
left as they read: their "position" is the sequencing's, which the glossary
says is a sequence position.

**A number's name.** Settled after the type was built, and the rule for
every number since:

1. A member with "Position" in its name is a `StreamPosition`.
2. A bare number, a `long`, is named for its kind: `Revision`, `Ordinal`,
   or `Sequence`, the store providers' own name for it on an event, their
   `seq_id`. "Sequence number" would say it better and "revision number"
   and "ordinal number" beside it; the store's word was taken because it is
   the store's, and what the backend reads is then what the client is given.
3. Where the kind can vary, it is a `StreamPosition`, whatever it is called.

Built of it: `Position` is `Sequence` on `EventRecord`, `AppendResult`,
`StreamAppendResult`, `ParkedMessageInfo` and `OutboxMessageInfo`, and on the
wire's messages that carry the same number, `sequence`, no field changing its
number. And the numbers whose kind varies are positions: a persistent
subscription's `Checkpoint` and `LastKnownPosition`, as its description and
its confirmation give them, the last `null` and never -1 where there is none;
a parked or an outbox message's `Position`, which was its `Number`; what a
parked message is replayed, skipped or listed by, in the client and through
the server's manager and repository; the `Position` a
`ParkedMessageNotFoundException` names; and
`SubscriptionMessage.Checkpoint`'s `Position`. A bare number converts to a
position of no stated kind, so those calls take `42`. The wire says a
subscription's kind where the client cannot know it, in a listing of messages
and in a consumer's confirmation, and takes the kind a caller states with a
number, which the server refuses where it is not the subscription's.

**Left.**

- The server's own types under the same rule, where they still pass a
  number and its kind apart: the loops of `StreamSubscription`, whose head
  and start are bare numbers of a kind the loop knows, null where there is
  none, though what they take and what they say are positions. They are
  left so until it is judged whether those loops and the catch-up
  subscription's can be one (`TODO.md`).
- What is not decided, above.

When: before the naming review's Core renames (`TODO.md`), which are made on
top of it, and before a first release, after which a rename costs an alias.

## A client for each stream, in place of the flat calls

The client had one class of two dozen methods, and fifteen of them took the
stream as a string: `ReadStreamAsync(direction, stream, from)`,
`AppendToStreamAsync(stream, ...)`, and five calls about a persistent
subscription's parked messages that each repeated the stream and the
subscription. That shape was the reference client's, taken to build quickly. It
is replaced, in the code already, by a client for the stream itself, got once and then worked with,
as a file is opened and then read.

This changes a goal: `VARIANCES.md` opens by saying the client keeps the
reference client's shape. It no longer has to. Code written against the
reference client is served by the adapter above, *KurrentDB's own protocol,
as a second gRPC adapter*, which lets that client reach this server as it
is; this client is then free to be the better one.

**The shape.**

    var orders = client.GetStream("orders-1");
    await orders.AppendAsync(StreamState.NoStream, events);
    await foreach (var e in orders.ReadAsync(Direction.Forwards, 42)) { ... }

    var all = client.GetStream("$all");
    await using var live = all.SubscribeAsync(StreamPosition.End, filter);

    var billing = orders.GetPersistentSubscription("billing");
    await billing.CreateAsync(settings);

- **`GetStream(name)` takes any name**, a stream's, `$all` or a virtual
  stream's, and makes no call: it is a name and the channel.
- **`StreamClient` is one sealed class with every operation**: read,
  subscribe, append, the metadata, reset, archive, delete, and its persistent
  subscriptions. It is the model of `System.IO.Stream`: one type, and what a
  given stream cannot do is refused when it is asked.
- **The client refuses nothing itself.** It makes the call and the server
  answers, as it must for every caller there is, this client being one of
  several. The client holds no rule about which kind of stream does what, so
  there is nothing to drift from the server, and a kind the server gains
  needs no new client. A refusal of an operation a stream does not support
  reaches the caller as a `NotSupportedException`, as a stream that cannot be
  written to gives one; a refusal for a permission or a state stays what it
  is today.
- **A number is a `StreamPosition`**, and a bare number converts to one of
  no stated kind, so a call takes `42`; the stream gives it its kind. Only
  ordinals are stated, `StreamPosition.Ordinal.Start`, as now.
- **A filter is an argument of a read and a subscription**, kept by `$all`
  alone, which the server says. The gateway has prefixes by stream name and
  by event type and nothing else: a virtual stream is a predicate already,
  so most of what the reference's filters are for is a stream to read.

**What a stream can do: `GetCapabilitiesAsync()`.** For a caller that wants
to look first. It asks the server each time and keeps nothing: the answer is
what this stream supports for this caller at that moment. Nothing is cached,
so nothing has to be refreshed or found stale, and the answer may take in
what only the server knows: the store's ordinals, the deletion level, the
caller's role and tenant, and, once there are access lists, what they allow. It is a snapshot
and no promise: the call after it can still be refused, as a write to a
file that said it could be written. An application that only reads and
appends never makes this call.

**A persistent subscription is a client of its own**, got from its stream:
`GetPersistentSubscription(name)`, with create, update, delete, its
description, connecting a consumer, and its parked messages and its outbox,
none of which then repeats the stream and the subscription. A subscription
over `$all` or a virtual stream is got from that stream's client.

**Getting a client checks nothing.** `GetStream` and
`GetPersistentSubscription` build an object from a name and the channel and
make no call. Code that knows its persistent subscription is there connects to
it at once; a subscription that is not there is the server's not-found on the
first call made.

**Creating a persistent subscription only where there is none:
`CreateIfNotExistsAsync(settings)`**, beside `CreateAsync`, for the code that
sets a subscription up each time it starts. It gives whether this call created
the subscription. It replaces what an application writes around the reference
client's create, which only throws: a catch for the subscription being there
already.

- **A persistent subscription there under other settings is refused**, with
  the error a create gives for a subscription that exists and a message that
  the settings differ. The call does not promise to succeed: a deployment with
  settings gone stale fails as it starts, and neither changes the subscription
  nor runs against one it did not describe. `UpdateAsync` is how settings are
  changed.
- **The kind of `Start` is compared as `StreamPosition.Matches` compares.** A
  start of no stated kind creates the persistent subscription in the stream's
  own kind, and matches a subscription there of any kind; a stated kind has to
  be the subscription's. A caller that stated none loses nothing: what the
  subscription hands back is of the subscription's kind, and a bare number
  given to it takes that kind.
- **Everything else is compared exactly**: the number of `Start`, the
  timeouts, the counts, the strategy, the filter. A start at the end is
  compared as stated, an end against an end, and not by the number the end was
  when the persistent subscription was made.
- **One name is one persistent subscription.** Two subscriptions on a virtual
  stream that differ only in kind would have every call state the kind, and a
  bare number could no longer take it from the subscription; a second name
  does the same. Whether two spellings are one name is the database's
  collation to say, as for a stream's name.
- **The server decides, in the one call**: the create request says that a
  persistent subscription there already is no error where its settings match.
  A client that caught the refusal and then read the settings to compare them
  could have the subscription changed between its two calls.

The same pair fits a tenant, `CreateIfNotExistsAsync` for a provisioning
script run more than once, and a delete, `DeleteIfExistsAsync` for a
persistent subscription; a tenant has no delete yet, and gets the pair with it
(*Deleting a tenant*, above). It does not fit a stream, which its
first append creates and whose expected state already says which is meant, nor
a credential, whose secret is given once, when it is made.

**What stays on the client itself**: an append to several streams, the listing
of persistent subscriptions, and the management of credentials and tenants.

**The wire** gains one call, a stream's capabilities, and a field on the
requests that create and delete, saying that the thing being there already,
or not being there, is no error. The rest is as it is, and the adapter for
the reference's protocol is not touched by any of it.

**Decided since.**

- **The flat methods go**, once the new ones do everything they did. There
  are no users to keep them for, and two shapes are twice the surface to
  test and to document.
- **The names are `StreamClient` and `PersistentSubscriptionClient`.** Built:
  `GetStream(name)` and `StreamClient`, with a stream's read, subscription,
  append, metadata, reset, archive and delete; `GetPersistentSubscription(name)`
  and `PersistentSubscriptionClient`, with create, update, delete, its
  description, a consumer's connection, and its parked messages and outbox.
  The flat calls are gone, and the examples and the tests use the new shape
  (`VARIANCES.md`, *The client has a client for each stream*). Nothing is
  left to build of this entry but a tenant's `DeleteIfExists`, which comes
  with its delete (*Deleting a tenant*, above).
- **A tenant's create is `CreateTenantIfNotExistsAsync`**, on the client's
  management calls, and gives the tenant with whether this call created it,
  since a script needs the id either way. A tenant has no setting but its
  name, so there is nothing to differ: the one found is given as it is, and
  one that was disabled stays disabled. Built.
- **`DeleteIfExistsAsync` is built for a persistent subscription**, and gives
  whether there was one to delete.
- **`CreateIfNotExistsAsync` is built for a persistent subscription.** A
  refusal for other settings names them: `DifferingSettings` on
  `PersistentSubscriptionExistsException`, `differing_settings` in the
  error's metadata. The timeouts are compared to the millisecond, which is
  what a subscription keeps.
- **`GetCapabilitiesAsync()` gives five values**, a `StreamCapabilities`:
  `DefaultPositionKind`, the kind a bare number is taken as;
  `SupportedPositionKinds`, every kind the stream is read in, ordinals among
  them where the stream and the store have them; and `CanAppend`,
  `CanArchive` and `CanDelete`, each true where the stream's shape, the
  deletion level and the caller's role and tenant all allow it. The kind is
  never required of a caller: a stream with one kind needs none stated, and
  ordinals are always asked for by name. Left out as copies of another
  answer or as knowable from the name: reset and metadata, which go with
  append, and a filter and a persistent subscription. Built.
- **The server's reason for an operation a stream does not take is
  `STREAM_OPERATION_NOT_SUPPORTED`**, with the stream and the operation,
  which the client gives as a `NotSupportedException`. Built: the server
  refuses so from the one place it judges a name, `StreamDescriptor`.
- **"Group" is not said**, in a name, on the wire or in prose. The thing is a
  persistent subscription everywhere: `PersistentSubscriptionSettings`, the
  four `PersistentSubscription…Exception`s, the wire's messages and its
  `PERSISTENT_SUBSCRIPTION_…` reasons. What the reference calls the group
  name is its name: `Name` on the thing itself, a `name` parameter and wire
  field, and `PersistentSubscription` beside `Stream` where an exception or
  an error's metadata names both. Built: the server's own types and its
  table say so too.

**Not decided.**

- A helper a layer above, that folds a stream into an aggregate and appends
  with the revision it read: a feature of its own, and not what a stream's
  client is named for, since the store takes no view of what a stream holds.

**Weighed and set aside.**

- **A type for each kind of stream**, with only the operations it has, so
  that appending to a virtual stream does not compile. One type that takes
  any name was preferred: uniform, and free to gain a kind. The mistake is
  found the first time the line runs.
- **The client checking before it calls**, by rules of its own or by a table
  the server publishes once. Either is a second copy of what the server
  decides, to be kept current.
- **A handle the server keeps open.** The client's is a name: nothing to
  close, and nothing an instance must remember between calls.
- **The stream inside `StreamPosition`.** A sequence is the same number in
  every stream its event is in, so a position bound to one stream would
  refuse what is right; and whether two names are one stream is the
  database's collation to say, not the client's.

When: after the numbers that are still bare are positions (*A position that
carries its kind*, above), which both shapes return alike, and before a
first release.
