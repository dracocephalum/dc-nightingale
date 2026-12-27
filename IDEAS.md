# Ideas

What might be worth doing, with nobody having decided that it belongs to the
product. An entry promises nothing, may be vague and may be wrong; it says
what would settle it where that is known. One that is taken up moves to
[`PLANNED.md`](PLANNED.md) or [`TODO.md`](TODO.md) and leaves here.

## A Polecat or Marten store upgraded in place

An application that already keeps its events in Polecat, or in Marten, could
point the gateway at that store and go on, with no export and import. The
gateway is built on those stores and adds tables of its own beside theirs,
so the tables would be there. The data is the doubt: the gateway writes its
own event wrapper, its metadata and its stream names with a category, and
events an application wrote through the store's own API have none of them.
What would settle it: reading a store written by a plain application through
the gateway, and listing what does not read, what reads wrongly, and what a
one-time pass over the store could add.

## Custom projections

KurrentDB runs projections its users write, which read streams and emit
events into new ones. The gateway has the system projections' streams as
virtual streams and nothing a user writes. A user's own code running in the
server is a wide surface, to keep safe and to keep compatible, and the
gateway leans the other way: few things it can be made to do, and little of
it exposed. What would settle it: a use that a subscription and an append
from the application's own process cannot serve.

## Link events

In KurrentDB a link is an event that points at another, which a reader
resolves; projections write them and so can anyone. The gateway keeps none:
a virtual stream is a predicate over the events, and ordinals are links of
the gateway's own that no caller writes. Links a caller writes would be a
second way to build a stream, with the bounds and the pruning that come with
it. What would settle it: the same question as for custom projections, with
which it belongs.
