# persistent-subscription

A persistent subscription against a Nightingale server, as a program
that narrates each step and as a test that asserts the same run.

## What it does

Creates a tenant of its own in the run's database and drives the run's
server, hosted in the program's own process on a loopback port, through the
client working in that tenant: append three events to a stream, set up a
persistent subscription over it from its start with one retry
before parking, the way code does each time it starts (created the first
time, left alone the second, refused under another retry count), consume
as the persistent subscription's one consumer, acknowledge two events,
refuse the payment once and see it come back with its retry count, refuse it
again and see it parked, leave, come back to a checkpoint that covers all
three revisions, ask the server about the persistent subscription and see where it runs, its
checkpoint against the stream's last revision and the one parked message,
list that parked message with its reason and its retry count,
replay that one parked message by itself while connected and
receive it at once, acknowledge it, and delete the persistent subscription,
twice, the second delete finding none and saying so.
The scenario's test runs exactly the same code and asserts the report it
returns.

## Run it

From the component's folder:

    dotnet run --project src/Dracocephalum.Nightingale.Examples.Polecat -- persistent-subscription

Its test is `PersistentSubscriptionTests` in the component's test project.

## Notes

A parked event counts as done for the persistent subscription's checkpoint, which is why the
second consumer is confirmed at revision 2 although revision 1 was never
acknowledged; the parked row keeps it, and replaying it by position, which
moves it to the persistent subscription's outbox and wakes the connected consumer, is what the
reference cannot do.
