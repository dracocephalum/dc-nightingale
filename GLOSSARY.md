# Glossary

The words this repository uses for its own ideas, and the ones it keeps apart.
A term here means the same in code, comments and documents; a name that would
blur two of them is the wrong name. `DESIGN.md` says why each thing is shaped
the way it is.

## The hierarchy

```text
System
└─ Store                    1..n, any store provider, mixed
   ├─ Catalog               1: a database of its own, or the journal's role
   └─ Journal               1..n: the transaction horizon, connections, replicas
      └─ Store partition    1..n: one sequence; positions, sequence head, tail
         └─ Tenant          1..n: virtual streams and their ordinals
            └─ Stream       revisions
               └─ Event
```

Each level belongs to exactly one above it. Three rules follow:

- **Positions compare only within a store partition.** A read across tenants
  of several partitions has no single order of positions.
- **A tenant is placed in one store partition for its life.** Moving it gives
  every one of its events a new position, so subscribers' checkpoints break:
  a move is a migration with a reset, never a quiet rebalance.
- **State goes where its scope is.** What belongs to a store partition lives
  in its journal, beside the events, in the same transactions and the same
  replicas: the ordinal links, the sequencer's progress, the sequence head.
  What belongs to the store lives in its catalog: tenants, credentials.

How the tenancy modes fill the levels:

| Mode | Catalog | Journals | Store partitions in a journal | Tenants in a partition |
|---|---|---|---|---|
| Shared, the default | the journal | 1 | 1 | many |
| Partitioned by tenant | the journal | 1 | one per tenant | 1 |
| Database per tenant | its own | one per tenant | 1 | 1 |
| Sharded | its own | n | 1 | many |
| Sharded and partitioned by tenant | its own | n | one per tenant | 1 |

## Levels and roles

| Term | Means | Not |
|---|---|---|
| **System** | Nightingale as a whole: its stores, the servers and the clients. What it knows of its stores, their names and connection strings, is configuration for now. | |
| **Store** | One store provider over one catalog and one or more journals, in one tenancy mode. Its name is unique in the system, and an address is a store and a tenant: `store=abc;tenant=def`. | not the database: a store may span several |
| **Catalog** | Where a store keeps its tenants and where each is placed, and the gateway's state for the whole store. *Explicit*: a database of its own, as database per tenant needs. *Implicit*: read from the store's configuration, with the journal holding the gateway's tables. | not "master database", which on SQL Server is a system database |
| **Control plane** | The database of the system's own tables and the calls that work on it: what exists, a store, a tenant, a credential, and the state each should be in. Events never pass through it. Its connection string is configuration, the one an instance needs before it can read anything else. | not a store's catalog, which is one store's; how the two stand to each other is open (`TODO.md`) |
| **Data plane** | The journals and what serves them: appends, reads and subscriptions. | |
| **Journal** | A database that holds events. The scope of a transaction horizon, of the gateway's connections and of a replica. | not a log |
| **Store partition** | The part of a journal with a sequence of its own: the one partition of a store not partitioned by tenant, or a tenant's own under partitioning by tenant. "Partition" alone where nothing else is meant. | not a table partition |
| **Table partition** | A physical partition of the events table. It lines up with a store partition under partitioning by tenant, and not under partitioning by archived stream or by range. | never a level of the hierarchy |
| **Tenant** | A name unique within its store, and the id the store provider keeps for it, `StoreTenantId`. | not unique across the system |
| **Replica** | A read-only copy of a journal. Its readers rely on the sequence head the primary keeps, since a replica cannot see the primary's open transactions. | |
| **Store provider** | An event-sourcing library the gateway runs on and leaves the heavy lifting to, the writes above all: Polecat on SQL Server, Marten on PostgreSQL (planned). It provides the event storage, its sessions and schema, and the high-water agent. | not the store, which is one provider's configured instance |
| **Client target** (protocol target) | A product whose clients the gateway means to serve through a protocol layer compatible with its own: KurrentDB. The older documents call it *the reference event store*, from when it was the only one. | not a store provider; the gateway never runs on it |
| **Gateway** | The server's role: the protocol, the subscriptions, and what it adds to a store provider. | |
| **Backend** | The gateway's implementation of its ports over one store provider, `Dracocephalum.Nightingale.Server.Polecat`. | |
| **Repository** | A port over one aggregate of the gateway's own tables, a root row and its children: `ITenantRepository`, `IPersistentSubscriptionRepository`. Each call is one read or one write, with no retry and nothing done beyond its tables; what an operation takes besides, a store readied or a directory told, is the service's above it. | never the store, whose events are the store provider's |
| **Service** (gRPC) | The gRPC face of one proto service, named for it: `TenantsService`. It reads the request off the wire, calls what holds the rules, and writes the answer or the refusal. It decides nothing. | not where a rule lives |
| **Manager** | What holds the rules of one thing and knows no transport: `TenantManager`, `CredentialManager`, `PersistentSubscriptionManager`. Made for each call, with the call's context; whatever a second transport would have to repeat belongs here. | never the gRPC service above it |
| **Call context** | `CallContext`: one call as what serves it sees it, who it is from, the tenant it named, its peer, and whether it is allowed what it asks. The transport opens it; a member is added by name when something of a call is needed. | not gRPC's `ServerCallContext`, which only the gRPC services see |
| **Permission** | One of the five things a call asks to be allowed: read a tenant's events, write them, manage its streams, manage credentials, manage tenants. | not a role, which is what a credential has |

## Numbers

| Term | Means | Not |
|---|---|---|
| **Sequence** | The series an event's number is drawn from, one per store partition: on Polecat the events table's identity column, or a tenant's sequence under partitioning by tenant; on Marten its events sequence. And an event's own number in it, `Sequence`, as the store providers name it on an event, their `seq_id`: rising, sparse, and unique within the partition. Which is meant, the series or a number, is told by whose it is: a partition's, or an event's. | not necessarily a database sequence object; not an offset in a log, as a client target's; not unique across partitions |
| **Position** | A place in a stream as it is read, `StreamPosition`: one of an event's three numbers, its revision, its sequence or its ordinal, with the kind it is. A member with "Position" in its name is one; a bare number is named for its kind, `Revision`, `Sequence` or `Ordinal`, and where the kind can vary it is a position and no bare number. Alone, in the sequencing's own text and types, the tails, the heads, the horizons and the sequencer, where every number is a sequence, "position" still means that. | not a number without its kind, outside the sequencing |
| **Sequence position** | A position of the kind `Sequence`: an event's sequence, as what a stream is read in. What `$all` and a virtual stream are read in. | |
| **Revision** | An event's place in its own stream, dense from 0. | |
| **Ordinal** | An event's dense number within a virtual stream, from 0, given after commit by the sequencer. Only these. | never the store provider's `tenant_ordinal`, which is a *partition key* |
| **Partition key** | The value of the partitioning column a store partitioned by tenant gives each tenant, which places its rows in their table partition (Polecat's `tenant_ordinal`). | not a *partition number*, which is SQL Server's slot the value maps to |
| **Locus** | The number a record carries in what it was read from, its revision, ordinal or position by what was read; weighed and set aside (`UNSUPPORTED.md`). | |

## Streams

| Term | Means | Not |
|---|---|---|
| **`$all`** | The order of positions of one store partition, read whole or for one tenant. | not every event of the system |
| **Virtual stream** | A stream with no events of its own, a predicate over `$all` within one tenant: `$ce-`, `$et-`, `$bc-`, `$streams`, `$category-`, `$de`, `$mde`. | |
| **Category** | A stream name up to its first hyphen after at least one character, otherwise the whole name; never empty. | |
| **Catch-up subscription** | A subscription to a stream from a position that catches up with what is there, then delivers what is appended, without end, and keeps no position: whoever reads it does. A client's own, served by the streams service; and the server's, `CatchUpSubscription`, which a persistent subscription reads its stream through, keeping the checkpoint itself. | not a persistent subscription, which is one whose position the server keeps |
| **Persistent subscription** | A named subscription to a stream, `$all` or a virtual stream whose checkpoint the server keeps: its consumers share its events, acknowledge them, and what is not acknowledged is retried or parked. One per stream and name. | never "group", the reference's word for its name and its consumers |
| **Link** | A row of `OrdinalLink`: an event's ordinal in one virtual stream. Every ordinal is one; an event's type link is the witness that it is numbered. | |
| **Last revision**, **last event** | Where a stream ends: a stream at its last revision, a virtual stream at its last event, or its last ordinal under ordinal numbering. A subscription reports it as `StreamLast`. | never a stream's "head" |
| **Kind** (of a position) | Which numbers a `StreamPosition` counts in, `StreamPositionKind`: a revision, a sequence position or an ordinal; `Any` where a caller stated none and the stream decides, never in what the server or the client hands back. A stream is read in one kind: a plain stream in revisions, `$all` in sequence positions, a virtual stream in sequence positions or, where a position states it, in ordinals. | not a `VirtualStreamKind`, which is the predicate a virtual stream is |
| **Stream range** | What a stream holds as it is read, `StreamRange`: the position reading it begins at, `First`, and the one it ends at, `Last`, of one kind. Neither is promised to be an event: a stream whose metadata hides every event begins beyond its end, and `$all` begins at 0 and ends at the sequence head. | not a range a read asks for; never a stream's "head" or "bounds" |

## Sequencing

| Term | Means | Not |
|---|---|---|
| **Sequence head** | The position of a store partition's sequence up to which every position is committed or given up; every read and subscription by position stops there. "Head" alone inside a type that already names its sequence. | never a stream's end |
| **High-water mark** | The store providers' word for a sequence head, and the value they keep of it. | |
| **Tail** | What follows a sequence head in a process and wakes whoever waits on it to move. | |
| **Poller** | The one loop of a process, for each journal, that looks at its sequences on an interval, or at once on an append made through the same process, and moves every tail of that journal: `SequenceTails`. | not a tail, which is one sequence's; one poller keeps them all |
| **Numbered** | How far the sequencer has given ordinals through a sequence. | |
| **Disabled**, **faulted** | Of the ordinal sequencer: switched off by the operator, every sequence at once; failing, again and again, to number one sequence, and trying again. Either way nothing is read by ordinal meanwhile. | |
| **Gap** | A position missing below a later one: its transaction is still open, rolled back, or a number the sequence lost. | |
| **Given up** | A gap the tail stops waiting for, so the sequence head moves past it. | |
| **Late commit** | A transaction committing below a position the sequence head or the sequencer already passed; possible only where readers read past an open transaction and the head gives a gap up by a wait rather than by the horizon. | |
| **Transaction horizon** | A journal's point before which the database reports no transaction still open that has written to it: on SQL Server the oldest open transaction, from `DBCC OPENTRAN`; on PostgreSQL the transactions of the database still in progress, from its snapshot. Once it passes a marker, nothing more can appear among the positions taken before the marker. | never stored: a question put to the database |
| **Marker** | A moment on a journal's own clock, taken to be judged by its horizon later. | |
| **Horizon checkpoint** | The highest position seen at a look, with a marker taken after it. Every position up to it is final once the horizon has passed the marker and the marker is older than the minimum age. | |
| **Minimum age** | How old a marker must be before its horizon is asked: the moment, on a database where it exists, between a transaction taking a position and the database seeing it write. Zero on SQL Server. | |
| **Partition horizon** | A store partition's transaction horizon: the transactions open since before a marker that could still commit one of its positions, those holding a lock in its part of the events or streams table. On SQL Server from the database's writers and its locks. | not the transaction horizon, which any writer in the journal holds |
| **Head strategy** | How a journal's tails judge a gap, chosen once when they start, the first the login may read: the partition horizon, the transaction horizon, or best effort, a wait of the store's stale threshold over reads that wait on an open row. | |
| **Scrub** | A re-check of a range for events without ordinals: the guardrail, the daily scrub, and the manual one (`PLANNED.md`, *Scrubs*); for where the head can be wrong, and opt-in. | |

## Scope and policy

| Term | Means | Not |
|---|---|---|
| **All tenants** | The scope of a read across every tenant of one store (`TenantScope.AllTenants`). | never across stores |
| **Wildcard** | The `*` value of the tenant header that asks for all tenants. | |
| **Global** | Reserved for one thing: a credential not bound to a tenant. "Global position", "global sequence" and "global numbering" in older text mean a sequence position, a sequence, and a read numbered by sequence position rather than by ordinal. | not a synonym for all tenants; a position is global only within its store partition |
| **Tier** | How a feature of a client target is served: the first (appends, reads, subscriptions) is never slowed for parity, the second has a path of its own at best effort, the third is a variance with a client-side workaround. | not "class" |
| **Variance** | A deliberate difference from a client target, recorded in `VARIANCES.md`. | |
