using System.Runtime.CompilerServices;

namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// A subscription to a stream as a client is served it: the stream's events from a position, in
/// order and without end, with the notes that tell the client where it stands, that the
/// subscription is confirmed, that it has caught up, that it has fallen behind. What a
/// protocol's service writes, message by message, whatever the wire.
/// </summary>
/// <remarks>
/// Not what a persistent subscription reads its stream through: that is
/// <see cref="CatchUpSubscription"/>, which says none of the notes and reports every stretch it
/// skipped (<c>TODO.md</c>).
/// </remarks>
/// <param name="store">The store the catch-up pages are read from.</param>
/// <param name="tail">The tail whose head a catch-up of <c>$all</c> or of a virtual stream reads up to, and whose numbering a subscription by ordinal waits on.</param>
/// <param name="router">The router the stream's events come through once the subscription has caught up.</param>
/// <param name="stream">The stream.</param>
/// <param name="from">Where to begin, inclusive; the end for only what comes after. Of the stream's own kind where it states none.</param>
/// <param name="filter">What to keep of <c>$all</c>; <see langword="null"/> for everything, and for any other stream.</param>
/// <param name="checkpointInterval">Under a filter, after how many positions examined without an event to deliver a checkpoint is sent. Positive.</param>
/// <param name="timeProvider">The clock the notes are stamped with.</param>
internal sealed class StreamSubscription(IStreamStore store, IStoreTail tail, StreamRouter router, StreamDescriptor stream, StreamPosition from, EventFilter? filter, int checkpointInterval, TimeProvider timeProvider)
{
    /// <summary>Gets the kind of position every number of the subscription is of.</summary>
    public StreamPositionKind PositionKind { get; } = stream.ResolvePositionKind(from.Kind);

    /// <summary>Reads the subscription from its start: a confirmation, then the events and the notes, forever.</summary>
    /// <param name="cancellationToken">The cancellation token, which is what ends the read.</param>
    /// <returns>The messages, in order, without end.</returns>
    public IAsyncEnumerable<SubscriptionMessage> ReadAsync(CancellationToken cancellationToken)
    {
        if (stream.Shape == StreamShape.All)
        {
            return filter is null ? FollowAll(cancellationToken) : FollowAllWithFilter(filter, cancellationToken);
        }

        if (stream.Shape == StreamShape.Virtual)
        {
            return PositionKind == StreamPositionKind.Ordinal ? FollowByOrdinal(cancellationToken) : FollowVirtualStream(cancellationToken);
        }

        return FollowPlainStream(cancellationToken);
    }

    private static StreamPosition? ToRevision(long? revision) => revision is { } value ? StreamPosition.Revision.From(value) : null;

    private static StreamPosition? ToSequence(long? sequence) => sequence is { } value ? StreamPosition.Sequence.From(value) : null;

    private static StreamPosition? ToOrdinal(long? ordinal) => ordinal is { } value ? StreamPosition.Ordinal.From(value) : null;

    /// <summary>
    /// A plain stream: confirm with the stream's last, deliver what is there, say so, then deliver
    /// what the router brings, in revision order, saying so after each batch. A stream that does
    /// not exist yet is confirmed with no last and waited for. The router is followed before the
    /// first read, so an event the read does not see yet is one the router brings; what the
    /// router brings ahead of the next revision, or a lapse for leaving too much unread, means the
    /// stream is read again from where the delivery stands, under a fresh following.
    /// </summary>
    private async IAsyncEnumerable<SubscriptionMessage> FollowPlainStream([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const int PageSize = StreamManager.PageSize;
        var id = Guid.NewGuid().ToString("D");
        var liveOnly = from.IsEnd;
        var next = liveOnly ? 0 : from.Value;

        var following = router.Follow(stream.Name);
        try
        {
            var page = await store.ReadAsync(stream.Name, Direction.Forwards, liveOnly ? long.MaxValue : next, PageSize, cancellationToken).ConfigureAwait(false);
            var head = page?.StreamRange.Last.Value;
            yield return new SubscriptionMessage.Confirmed(id, ToRevision(head));
            if (liveOnly)
            {
                next = head is { } last ? last + 1 : 0;
                page = null;
            }

            while (true)
            {
                var behind = false;
                while (page is not null)
                {
                    if (page.Events.Count == PageSize && page.StreamRange.Last.Value > page.Events[^1].Revision && !behind)
                    {
                        behind = true;
                        yield return new SubscriptionMessage.FellBehind(
                            StreamPosition.Revision.From(page.StreamRange.Last.Value),
                            page.StreamRange.Last.Value - Math.Max(next, page.StreamRange.First.Value) + 1,
                            timeProvider.GetUtcNow());
                    }

                    foreach (var record in page.Events)
                    {
                        yield return new SubscriptionMessage.Recorded(record);
                    }

                    if (page.Events.Count > 0)
                    {
                        next = page.Events[^1].Revision + 1;
                    }

                    var last = page.StreamRange.Last.Value;
                    head = last;
                    if (page.Events.Count < PageSize)
                    {
                        // Read through the head, whatever the stream's metadata hid after the
                        // last event, so what the router brings next is not ahead of it.
                        next = Math.Max(next, last + 1);
                        page = null;
                    }
                    else
                    {
                        page = await store.ReadAsync(stream.Name, Direction.Forwards, next, PageSize, cancellationToken).ConfigureAwait(false);
                    }
                }

                yield return new SubscriptionMessage.CaughtUp(ToRevision(head), timeProvider.GetUtcNow());

                var ahead = false;
                while (!ahead && await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var delivered = false;
                    while (following.Events.TryRead(out var record))
                    {
                        if (record.Revision < next)
                        {
                            continue;
                        }

                        if (record.Revision > next)
                        {
                            ahead = true;
                            break;
                        }

                        yield return new SubscriptionMessage.Recorded(record);
                        next = record.Revision + 1;
                        head = record.Revision;
                        delivered = true;
                    }

                    if (delivered && !ahead)
                    {
                        yield return new SubscriptionMessage.CaughtUp(ToRevision(head), timeProvider.GetUtcNow());
                    }
                }

                following.Dispose();
                following = router.Follow(stream.Name);
                page = await store.ReadAsync(stream.Name, Direction.Forwards, next, PageSize, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            following.Dispose();
        }
    }

    /// <summary>
    /// A subscription to <c>$all</c>: the same shape as a stream's, with the store's head as the
    /// bound of every catch-up page, then what the router brings, saying so after each batch with
    /// the last position delivered. Followed before the head is taken, so an event the catch-up
    /// does not see is one the router brings; what was delivered already is skipped. A lapse means
    /// catching up again from where the delivery stands, under a fresh following.
    /// </summary>
    private async IAsyncEnumerable<SubscriptionMessage> FollowAll([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(StreamNames.All);
        try
        {
            // From the end means after now, so the head is brought up to date first; from anywhere
            // else the catch-up reads whatever the poller has seen and the router delivers the rest.
            var head = from.IsEnd ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var next = from.IsEnd ? head + 1 : from.Value;
            yield return new SubscriptionMessage.Confirmed(id, ToSequence(head));

            while (true)
            {
                var behind = false;
                while (head > 0 && next <= head)
                {
                    var page = await store.ReadAllAsync(Direction.Forwards, next, head, StreamManager.PageSize, cancellationToken).ConfigureAwait(false);
                    if (page.Count == StreamManager.PageSize && page[^1].Sequence < head && !behind)
                    {
                        behind = true;
                        yield return new SubscriptionMessage.FellBehind(StreamPosition.Sequence.From(head), head - page[^1].Sequence, timeProvider.GetUtcNow());
                    }

                    foreach (var record in page)
                    {
                        yield return new SubscriptionMessage.Recorded(record);
                    }

                    next = page.Count < StreamManager.PageSize ? head + 1 : page[^1].Sequence + 1;
                }

                yield return new SubscriptionMessage.CaughtUp(ToSequence(head), timeProvider.GetUtcNow());

                while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var delivered = false;
                    while (following.Events.TryRead(out var record))
                    {
                        if (record.Sequence < next)
                        {
                            continue;
                        }

                        yield return new SubscriptionMessage.Recorded(record);
                        next = record.Sequence + 1;
                        head = record.Sequence;
                        delivered = true;
                    }

                    if (delivered)
                    {
                        yield return new SubscriptionMessage.CaughtUp(ToSequence(head), timeProvider.GetUtcNow());
                    }
                }

                following.Dispose();
                following = router.Follow(StreamNames.All);
                head = tail.Head;
            }
        }
        finally
        {
            following.Dispose();
        }
    }

    /// <summary>
    /// A subscription to <c>$all</c> under a filter: the shape of the unfiltered one, catching up
    /// stretch by stretch through the store's scan and then keeping, of what the router brings,
    /// what the filter keeps. Positions examined without an event to deliver are counted, and at
    /// the interval a checkpoint carries the last of them, so a consumer's position advances over
    /// a quiet stretch; an event delivered starts the count again. The head said with caught up
    /// is the last position examined. No fell-behind: how many events a stretch holds for the
    /// filter is not known until it is scanned.
    /// </summary>
    private async IAsyncEnumerable<SubscriptionMessage> FollowAllWithFilter(EventFilter kept, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(StreamNames.All);
        try
        {
            var head = from.IsEnd ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var next = from.IsEnd ? head + 1 : from.Value;
            yield return new SubscriptionMessage.Confirmed(id, ToSequence(head));

            // Positions examined since the last event delivered or checkpoint sent.
            var quiet = 0L;
            while (true)
            {
                while (head > 0 && next <= head)
                {
                    var slice = await store.ScanAllAsync(kept, Direction.Forwards, next, head, StreamManager.ScanWindow, StreamManager.PageSize, cancellationToken).ConfigureAwait(false);
                    foreach (var record in slice.Events)
                    {
                        yield return new SubscriptionMessage.Recorded(record);
                    }

                    quiet = slice.Events.Count > 0 ? slice.Through - slice.Events[^1].Sequence : quiet + slice.Through - next + 1;
                    next = slice.Through + 1;
                    if (quiet >= checkpointInterval)
                    {
                        yield return new SubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(slice.Through), timeProvider.GetUtcNow());
                        quiet = 0;
                    }
                }

                yield return new SubscriptionMessage.CaughtUp(ToSequence(head), timeProvider.GetUtcNow());

                while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var delivered = false;
                    while (following.Events.TryRead(out var record))
                    {
                        if (record.Sequence < next)
                        {
                            continue;
                        }

                        next = record.Sequence + 1;
                        head = record.Sequence;
                        if (kept.Matches(record.Stream, record.Type))
                        {
                            yield return new SubscriptionMessage.Recorded(record);
                            delivered = true;
                            quiet = 0;
                        }
                        else if (++quiet >= checkpointInterval)
                        {
                            yield return new SubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(record.Sequence), timeProvider.GetUtcNow());
                            quiet = 0;
                        }
                    }

                    if (delivered)
                    {
                        yield return new SubscriptionMessage.CaughtUp(ToSequence(head), timeProvider.GetUtcNow());
                    }
                }

                following.Dispose();
                following = router.Follow(StreamNames.All);
                head = tail.Head;
            }
        }
        finally
        {
            following.Dispose();
        }
    }

    /// <summary>
    /// A subscription to a virtual stream: the shape of <c>$all</c>'s, over the predicate, which the
    /// router evaluates through the store too. The head it reports is always the stream's own
    /// last event, so a quiet category keeps a stable head while the store moves on, and an
    /// advance of the store that brings it nothing is silent.
    /// </summary>
    private async IAsyncEnumerable<SubscriptionMessage> FollowVirtualStream([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var virtualStream = stream.Virtual;
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(virtualStream.Name);
        try
        {
            var head = from.IsEnd ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var range = await store.GetVirtualStreamRangeAsync(virtualStream, head, cancellationToken).ConfigureAwait(false);
            var own = range?.Last.Value;
            var next = from.IsEnd ? head + 1 : from.Value;
            yield return new SubscriptionMessage.Confirmed(id, ToSequence(own));

            // The first catch-up always says it is done, even with nothing to deliver; a catch-up
            // after a lapse says so only when it delivered.
            var delivered = true;
            while (true)
            {
                var behind = false;
                while (head > 0 && next <= head)
                {
                    var page = await store.ReadVirtualAsync(virtualStream, Direction.Forwards, next, head, StreamManager.PageSize, cancellationToken).ConfigureAwait(false);
                    if (page.Count == StreamManager.PageSize && !behind)
                    {
                        var rest = await store.CountVirtualAsync(virtualStream, page[^1].Sequence, head, cancellationToken).ConfigureAwait(false);
                        if (rest > 0)
                        {
                            // The stream's own last under this head, read again: after a lapse the last
                            // event delivered is no longer where the stream ends.
                            behind = true;
                            var ends = (await store.GetVirtualStreamRangeAsync(virtualStream, head, cancellationToken).ConfigureAwait(false))?.Last.Value ?? page[^1].Sequence;
                            yield return new SubscriptionMessage.FellBehind(StreamPosition.Sequence.From(ends), rest + page.Count, timeProvider.GetUtcNow());
                        }
                    }

                    foreach (var record in page)
                    {
                        yield return new SubscriptionMessage.Recorded(record);
                        own = record.Sequence;
                        delivered = true;
                    }

                    next = page.Count < StreamManager.PageSize ? head + 1 : page[^1].Sequence + 1;
                }

                if (delivered)
                {
                    yield return new SubscriptionMessage.CaughtUp(ToSequence(own), timeProvider.GetUtcNow());
                }

                while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    delivered = false;
                    while (following.Events.TryRead(out var record))
                    {
                        if (record.Sequence < next)
                        {
                            continue;
                        }

                        yield return new SubscriptionMessage.Recorded(record);
                        own = record.Sequence;
                        next = record.Sequence + 1;
                        delivered = true;
                    }

                    if (delivered)
                    {
                        yield return new SubscriptionMessage.CaughtUp(ToSequence(own), timeProvider.GetUtcNow());
                    }
                }

                following.Dispose();
                following = router.Follow(virtualStream.Name);
                head = tail.Head;
                delivered = false;
            }
        }
        finally
        {
            following.Dispose();
        }
    }

    /// <summary>
    /// A subscription to a virtual stream by ordinal. Every number is an ordinal: the confirmation
    /// carries the highest one assigned, or none when none is, and from the end means after that.
    /// The catch-up drains the numbered rows; the live phase waits on the tail like every other
    /// subscription, then looks for newly numbered rows, and while the sequencer is still behind
    /// the head it woke for, waits for the numbering to reach it rather than for an advance that
    /// a quiet store would never bring. A store advance that brings this stream nothing is
    /// silent, as under global numbering.
    /// </summary>
    private async IAsyncEnumerable<SubscriptionMessage> FollowByOrdinal([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var virtualStream = stream.Virtual;
        var id = Guid.NewGuid().ToString("D");
        var observed = tail.Head;
        var range = await store.GetOrdinalRangeAsync(virtualStream, cancellationToken).ConfigureAwait(false);
        var own = range?.Last.Value;
        var next = from.IsEnd ? own is { } assigned ? assigned + 1 : 0 : from.Value;
        yield return new SubscriptionMessage.Confirmed(id, ToOrdinal(own));

        var delivered = true;
        while (true)
        {
            var behind = false;
            var numbered = tail.Numbered;
            while (true)
            {
                var page = await store.ReadByOrdinalAsync(virtualStream, Direction.Forwards, next, StreamManager.PageSize, cancellationToken).ConfigureAwait(false);
                if (page.Count == 0)
                {
                    break;
                }

                if (page.Count == StreamManager.PageSize && !behind)
                {
                    // Ordinals are dense, so the distance to the highest assigned one is the count,
                    // holes included.
                    var head = (await store.GetOrdinalRangeAsync(virtualStream, cancellationToken).ConfigureAwait(false))?.Last.Value;
                    if (head is { } highest && highest > page[^1].RequireOrdinal())
                    {
                        behind = true;
                        yield return new SubscriptionMessage.FellBehind(StreamPosition.Ordinal.From(highest), highest - next + 1, timeProvider.GetUtcNow());
                    }
                }

                foreach (var record in page)
                {
                    yield return new SubscriptionMessage.Recorded(record);
                    own = record.RequireOrdinal();
                    delivered = true;
                }

                next = page[^1].RequireOrdinal() + 1;
                if (page.Count < StreamManager.PageSize)
                {
                    break;
                }
            }

            if (delivered)
            {
                yield return new SubscriptionMessage.CaughtUp(ToOrdinal(own), timeProvider.GetUtcNow());
                delivered = false;
            }

            // If everything up to the observed head was numbered before the read began, the read
            // saw it all and the next thing to wait for is an advance; otherwise the sequencer
            // is behind, and the next look follows its progress.
            observed = await tail.WaitForMoreNumberedAsync(numbered, observed, cancellationToken).ConfigureAwait(false);
        }
    }
}
