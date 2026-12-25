# catch-up-subscription

Two catch-up subscriptions against a Nightingale server, then a filtered one
and a filtered persistent subscription over `$all`, as a program that narrates each
step and as a test that asserts the same run.

## What it does

Creates a tenant of its own in the run's database and drives the run's
server, hosted in the program's own process on a loopback port, through the
client working in that tenant: append two events to a stream, subscribe to
that stream from its start and watch it catch up and say so, subscribe to
`$all` from its end, which in a tenant is the tenant's own, append to two
streams while both subscriptions are live, and see the stream subscription
deliver its one new event and the `$all` subscription deliver both in
position order. Then it subscribes to `$all` from the start with a filter on
the event type, `EventTypeFilter.Prefix("order_")`, and sees the three orders
delivered, the shipment left out, and a checkpoint carrying the shipment's
position, so a consumer's position moves past what the filter did not keep;
and it creates a persistent subscription over `$all` with a filter on the stream
name, `StreamFilter.Prefix("orders-")`, consumes and acknowledges the three
orders, and reads the persistent subscription's checkpoint standing at the shipment's position
too. Then it disposes the subscriptions.
The scenario's test runs exactly the same code and asserts the report it
returns.

## Run it

From the component's folder:

    dotnet run --project src/Dracocephalum.Nightingale.Examples.Polecat -- catch-up-subscription

Its test is `CatchUpSubscriptionTests` in the component's test project.

## Notes

Live delivery waits on the server's tails. An append made through the same
server instance wakes them, so the event arrives as soon as the sequence head is read;
one made through another instance is found at the tails' next look at the
sequence head, a quarter of a second while events flow.
