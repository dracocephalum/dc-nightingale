# polecat

The scenarios of the Polecat-backed server, in one program: each runs end to
end against a local SQL Server and narrates its steps, and each has a test
that runs the same code and asserts what it reports.

| | |
|---|---|
| Category | `examples/` |
| Kind | tool |
| Solution | `Dracocephalum.Nightingale.Examples.Polecat.slnx` |
| Projects | `src/Dracocephalum.Nightingale.Examples.Polecat`, `test/Dracocephalum.Nightingale.Examples.Polecat.Tests` |

## What it does

A run reserves a random database name on the local SQL Server and hosts the
run's server in the program's own process on a loopback port, which creates
and initializes that database; every scenario asked for then creates a tenant
of its own in it, drives the server through the client working in that
tenant, and the run drops the database on the way out. Stream names, persistent subscriptions
and ordinals are per tenant, so the scenarios keep their names without seeing
one another; positions are the store's, so a scenario reads them off its own
events rather than expecting a fresh store's, and a scenario that reads `$all`
or a virtual stream right after appending waits for the store's mark to cover
its appends first, since a gap another scenario left holds the mark back for a
moment (`VARIANCES.md`, the forward reads of `$all`). A scenario that needs a server
setting the run's server does not have starts another server over the same
database. A scenario is a folder under the source project with its code and a
README that walks through it.

| Scenario | Shows |
|---|---|
| [`append-and-read`](src/Dracocephalum.Nightingale.Examples.Polecat/AppendAndRead/README.md) | the client round trip: append, read both ways, conflict, idempotent retry |
| [`binary-data`](src/Dracocephalum.Nightingale.Examples.Polecat/BinaryData/README.md) | an event's second body: personal data encrypted under its subject's own key, carried as binary data beside JSON that stays readable, decrypted, then forgotten by destroying the key while the JSON still says what happened; an event of binary data alone reading back with `{}`; the same bytes through `$ce-`; a content type without binary data refused |
| [`catch-up-subscription`](src/Dracocephalum.Nightingale.Examples.Polecat/CatchUpSubscription/README.md) | two catch-up subscriptions, to a stream from its start and to `$all` from its end: catch up, caught-up note, live delivery in order |
| [`category-stream`](src/Dracocephalum.Nightingale.Examples.Polecat/CategoryStream/README.md) | the virtual streams: read `$ce-orders` and `$et-order_placed` across plain streams, subscribe to the category and see only its events |
| [`category-ordinals`](src/Dracocephalum.Nightingale.Examples.Polecat/CategoryOrdinals/README.md) | the virtual streams by ordinal, on a store initialized with ordinals: dense numbers whose range is a count, a subscription confirmed at an ordinal, and the holes a delete leaves |
| [`cluster-redirect`](src/Dracocephalum.Nightingale.Examples.Polecat/ClusterRedirect/README.md) | two instances over one store: a persistent subscription runs where its consumer connected, the other instance refuses with that address, and the client goes there |
| [`competing-consumers`](src/Dracocephalum.Nightingale.Examples.Polecat/CompetingConsumers/README.md) | two consumers on one persistent subscription: a pinned subscription shares its streams out between them, the owner describes both, an update ends both calls, and a consumer that leaves while holding an event has it handed to the other at once, not counted as a retry |
| [`credentials-and-tenants`](src/Dracocephalum.Nightingale.Examples.Polecat/CredentialsAndTenants/README.md) | credentials and tenants: an ops credential and a user bound to the default tenant, what each may do, a password changed by its owner, a second tenant with a credential kept to it, and the tenant disabled |
| [`multi-stream-append`](src/Dracocephalum.Nightingale.Examples.Polecat/MultiStreamAppend/README.md) | an append to several streams in one commit: two accounts opened together, a transfer that debits one and credits the other on the condition that the sender's freeze stream does not exist, a second transfer on stale revisions refused with both accounts named, the check refusing once the account is frozen, an account opened with its metadata, and a reset through metadata refused |
| [`persistent-subscription`](src/Dracocephalum.Nightingale.Examples.Polecat/PersistentSubscription/README.md) | a persistent subscription: create, consume with acknowledgements, retry and park, replay the parked message, resume from the checkpoint, delete |
| [`reset-archive-delete`](src/Dracocephalum.Nightingale.Examples.Polecat/ResetArchiveDelete/README.md) | a reset hides a stream from its reads until its next append, which continues its revisions, while `$ce-` keeps its events; an archive hides it from every read and refuses appends; a delete removes it and frees the name; a stale revision is refused; a server with the default settings refuses to archive and still resets |
| [`stream-listings`](src/Dracocephalum.Nightingale.Examples.Polecat/StreamListings/README.md) | the virtual streams over a workflow and over the streams: `$bc-checkout-1` across the streams it touched, `$streams` and `$category-orders` by each stream's first event, the stream named just `orders` in `$ce-orders`, `$all` filtered by a whole category, by a prefix and by an exact type, and a subscription to `$streams` handed a stream as it begins |
| [`stream-metadata`](src/Dracocephalum.Nightingale.Examples.Polecat/StreamMetadata/README.md) | a stream's metadata: set before the stream's first event and read back, a stale set refused on the metadata stream's revision, the history as `$$orders-1`, `$acl` refused, and the metadata events in `$all` and `$mde` but not `$de` |

What the scenarios share is in the `Common` folder: the environment's `master`
connection string, the throwaway database, the in-process server with a client
opened from its connection string, the run that holds the database, the
server and the tenants, and the program around the scenarios.

## Run it

    dotnet build Dracocephalum.Nightingale.Examples.Polecat.slnx --nologo -v:q
    dotnet test  Dracocephalum.Nightingale.Examples.Polecat.slnx

    dotnet run --project src/Dracocephalum.Nightingale.Examples.Polecat
    dotnet run --project src/Dracocephalum.Nightingale.Examples.Polecat -- append-and-read
    dotnet run --project src/Dracocephalum.Nightingale.Examples.Polecat -- all

Without an argument the program lists the scenarios. With names it runs those
in the order given, and with `all` every one, going on after a failure. The
exit code is 0 when every scenario asked for completed, 1 when one failed and
2 when a name is not a scenario's.

The tests share one run, as the program does, and run the scenarios one at a
time, a test per scenario; the tests of the program itself drive it with
delegates in place of scenarios.

## Configuration

One assumption: a SQL Server reachable with a connection string to its `master`
database, with permission to create and drop databases. The environment variable
`NIGHTINGALE_SQLSERVER` names it; when unset, the local default is used:

    Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Command Timeout=300

Every run leaves the server as it found it: the database the run's server
creates is dropped at the end, whether the scenarios passed or failed.

## Notes

To add a scenario: a folder with a `Scenario` and a `README.md`, a line in
`Scenarios.cs`, a test class, and a row in the table above. A scenario that
needs a server setting the default host does not have starts a server of its
own over the run's database and adjusts the options, as the deletion scenario
does; a store setting fixed when the database is initialized, such as the
ordinals, is the run's and every sample server's.

References the client and the Polecat components as projects, the recorded
workaround while no package feed exists; a real application would reference
the two packages.
