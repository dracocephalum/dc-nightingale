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
/// <param name="router">The router the stream's events come through once the subscription has caught up.</param>
/// <param name="stream">The stream.</param>
/// <param name="from">Where to begin, inclusive; the end for only what comes after. Of the stream's own kind where it states none.</param>
/// <param name="timeProvider">The clock the notes are stamped with.</param>
internal sealed class StreamSubscription(IStreamStore store, StreamRouter router, StreamDescriptor stream, StreamPosition from, TimeProvider timeProvider)
{
    /// <summary>Gets the kind of position every number of the subscription is of.</summary>
    public StreamPositionKind PositionKind { get; } = stream.ResolvePositionKind(from.Kind);

    /// <summary>Reads the subscription from its start: a confirmation, then the events and the notes, forever.</summary>
    /// <param name="cancellationToken">The cancellation token, which is what ends the read.</param>
    /// <returns>The messages, in order, without end.</returns>
    public IAsyncEnumerable<SubscriptionMessage> ReadAsync(CancellationToken cancellationToken) =>
        stream.Shape is StreamShape.All or StreamShape.Virtual
            ? throw new NotSupportedException($"A subscription to '{stream.Name}' is not served from here yet.")
            : FollowPlainStream(cancellationToken);

    private static StreamPosition? ToRevision(long? revision) => revision is { } value ? StreamPosition.Revision.From(value) : null;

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
}
