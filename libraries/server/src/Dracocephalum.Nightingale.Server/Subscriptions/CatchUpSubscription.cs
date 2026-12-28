using System.Runtime.CompilerServices;

namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// The server's own catch-up subscription to a stream, from a position: the pages that catch up
/// with it, then whatever each advance of the tail brings, in order and without end. It keeps no
/// position; whoever reads it does. A persistent subscription reads its stream through one
/// and keeps the checkpoint, which is what makes the persistent subscription's subscription persistent.
/// </summary>
/// <remarks>
/// Not what serves a client's subscription: that is <see cref="StreamSubscription"/>, which
/// also tells the client where the stream ends and where it stands, and shares only
/// <see cref="ScanWindow"/> and the tail's wait for the numbering (<c>TODO.md</c>).
/// </remarks>
/// <param name="store">The store the catch-up pages are read from.</param>
/// <param name="tail">The tail whose head the catch-up reads up to and whose advance is waited for.</param>
/// <param name="router">The router the stream's events come through once the subscription has caught up.</param>
/// <param name="stream">The stream: a stream, <c>$all</c> or a virtual stream.</param>
/// <param name="from">Where to begin, inclusive: a revision for a stream, a sequence for <c>$all</c> or a virtual stream, an ordinal for a virtual stream read by ordinal; or the end, which the subscription finds itself and begins after. A position of no stated kind is of the stream's own.</param>
/// <param name="pageSize">How many events one store call asks for.</param>
/// <param name="filter">What to keep of <c>$all</c>; <see langword="null"/> for everything, and for any other stream.</param>
internal sealed class CatchUpSubscription(IStreamStore store, IStoreTail tail, StreamRouter router, StreamDescriptor stream, StreamPosition from, int pageSize, EventFilter? filter)
{
    /// <summary>
    /// The most positions one scan of <c>$all</c> under a filter examines: what bounds a call over
    /// a stretch the filter keeps nothing of, and what a checkpoint advances by at most at a time.
    /// </summary>
    public const int ScanWindow = 4096;

    private readonly StreamPositionKind _kind = stream.ResolvePositionKind(from.Kind);

    // The end of $all or of a virtual stream by sequence is after the head as it stood when the
    // subscription was made, not when it is first read: what is appended in between is delivered.
    private readonly long _afterHead = tail.Head + 1;

    /// <summary>Reads the subscription from its start: the stream's events from there, in order, forever.</summary>
    /// <param name="cancellationToken">The cancellation token, which is what ends the read.</param>
    /// <returns>The events, in order, without end; under a filter, the stretches examined that held none for it as checkpoints.</returns>
    public IAsyncEnumerable<CatchUpSubscriptionMessage> ReadAsync(CancellationToken cancellationToken)
    {
        if (stream.Shape == StreamShape.All)
        {
            return filter is null
                ? FollowBySequencePosition(null, cancellationToken)
                : FollowAllWithFilter(filter, cancellationToken);
        }

        if (stream.Shape == StreamShape.Virtual)
        {
            return _kind == StreamPositionKind.Ordinal
                ? FollowByOrdinal(stream.Virtual, cancellationToken)
                : FollowBySequencePosition(stream.Virtual, cancellationToken);
        }

        return FollowPlainStream(cancellationToken);
    }

    /// <summary>
    /// A plain stream, by revision: followed at the router before the catch-up reads, so an event
    /// the reads do not see yet is one the router brings; then what the router brings, in revision
    /// order only. What is behind the next revision was read already; what is ahead of it means
    /// the stream is read again from the next revision, as it is when the follower has lapsed.
    /// </summary>
    private async IAsyncEnumerable<CatchUpSubscriptionMessage> FollowPlainStream([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var next = from.IsEnd ? await FindNextRevisionAsync(cancellationToken).ConfigureAwait(false) : from.Value;
        while (true)
        {
            using var following = router.Follow(stream.Name);
            while (true)
            {
                var page = await store.ReadAsync(stream.Name, Direction.Forwards, next, pageSize, cancellationToken).ConfigureAwait(false);
                if (page is null)
                {
                    break;
                }

                foreach (var record in page.Events)
                {
                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                }

                if (page.Events.Count > 0)
                {
                    next = page.Events[^1].Revision + 1;
                }

                // A short page has read through the stream's last, whatever the stream's metadata
                // hid after its last event; without this, a stream it hides entirely would leave
                // the subscription before the first revision, and every live event would be ahead
                // of it.
                if (page.Events.Count < pageSize)
                {
                    next = Math.Max(next, page.StreamRange.Last.Value + 1);
                    break;
                }
            }

            var ahead = false;
            while (!ahead && await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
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

                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                    next = record.Revision + 1;
                }
            }
        }
    }

    /// <summary>
    /// <c>$all</c> or a virtual stream, by sequence position: followed at the router before the
    /// catch-up reads up to the sequence head as it stands, then what the router brings, skipping
    /// what the catch-up delivered already. A lapse means catching up again from where the
    /// delivery stands.
    /// </summary>
    private async IAsyncEnumerable<CatchUpSubscriptionMessage> FollowBySequencePosition(VirtualStreamName? virtualStream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var next = from.IsEnd ? _afterHead : from.Value;
        while (true)
        {
            using var following = router.Follow(virtualStream?.Name ?? StreamNames.All);
            var head = tail.Head;
            while (head > 0 && next <= head)
            {
                var page = await store.ReadPageAsync(stream, StreamPositionKind.Sequence, Direction.Forwards, next, head, pageSize, cancellationToken).ConfigureAwait(false);
                foreach (var record in page)
                {
                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                }

                next = page.Count < pageSize ? head + 1 : page[^1].Sequence + 1;
            }

            while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (following.Events.TryRead(out var record))
                {
                    if (record.Sequence < next)
                    {
                        continue;
                    }

                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                    next = record.Sequence + 1;
                }
            }
        }
    }

    /// <summary>
    /// <c>$all</c> under a filter: the shape of <see cref="FollowBySequencePosition"/>, catching up
    /// through the store's scan a stretch at a time and keeping, of what the router brings, what
    /// the filter keeps. A stretch examined past the last event kept, and what the router brought
    /// that the filter did not keep, are reported as checkpoints, after the events before them, so a
    /// persistent subscription's checkpoint can advance over them.
    /// </summary>
    private async IAsyncEnumerable<CatchUpSubscriptionMessage> FollowAllWithFilter(EventFilter kept, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var next = from.IsEnd ? _afterHead : from.Value;
        while (true)
        {
            using var following = router.Follow(StreamNames.All);
            var head = tail.Head;
            while (head > 0 && next <= head)
            {
                var slice = await store.ScanAllAsync(kept, Direction.Forwards, next, head, ScanWindow, pageSize, cancellationToken).ConfigureAwait(false);
                foreach (var record in slice.Events)
                {
                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                }

                if (slice.Events.Count == 0 || slice.Through > slice.Events[^1].Sequence)
                {
                    yield return new CatchUpSubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(slice.Through));
                }

                next = slice.Through + 1;
            }

            while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                long? skippedThrough = null;
                while (following.Events.TryRead(out var record))
                {
                    if (record.Sequence < next)
                    {
                        continue;
                    }

                    next = record.Sequence + 1;
                    if (!kept.Matches(record.Stream, record.Type))
                    {
                        skippedThrough = record.Sequence;
                        continue;
                    }

                    // What was skipped before this event is reported first, so a checkpoint can
                    // stand there while the event is in flight.
                    if (skippedThrough is { } skipped)
                    {
                        yield return new CatchUpSubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(skipped));
                        skippedThrough = null;
                    }

                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                }

                if (skippedThrough is { } left)
                {
                    yield return new CatchUpSubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(left));
                }
            }
        }
    }

    /// <summary>
    /// A virtual stream, by ordinal: every numbered row from the next ordinal, then a wait on the
    /// tail for more to be numbered. The router is not followed: an event is delivered once the
    /// sequencer has numbered it, not when it is appended.
    /// </summary>
    private async IAsyncEnumerable<CatchUpSubscriptionMessage> FollowByOrdinal(VirtualStreamName virtualStream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var next = from.IsEnd ? await FindNextOrdinalAsync(virtualStream, cancellationToken).ConfigureAwait(false) : from.Value;
        var observed = tail.Head;
        while (true)
        {
            var numbered = tail.Numbered;
            while (true)
            {
                var page = await store.ReadByOrdinalAsync(virtualStream, Direction.Forwards, next, pageSize, cancellationToken).ConfigureAwait(false);
                foreach (var record in page)
                {
                    yield return new CatchUpSubscriptionMessage.Recorded(record);
                    next = record.RequireOrdinal() + 1;
                }

                if (page.Count < pageSize)
                {
                    break;
                }
            }

            observed = await tail.WaitForMoreNumberedAsync(numbered, observed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Where a plain stream's subscription from the end begins: after the stream's last revision, and at the beginning of a stream that is not there yet.</summary>
    private async Task<long> FindNextRevisionAsync(CancellationToken cancellationToken)
    {
        var page = await store.ReadAsync(stream.Name, Direction.Forwards, long.MaxValue, 1, cancellationToken).ConfigureAwait(false);
        return page is null ? 0 : page.StreamRange.Last.Value + 1;
    }

    /// <summary>Where a subscription by ordinal from the end begins: after the highest ordinal assigned, and at the beginning where none is.</summary>
    private async Task<long> FindNextOrdinalAsync(VirtualStreamName virtualStream, CancellationToken cancellationToken)
    {
        var range = await store.GetOrdinalRangeAsync(virtualStream, cancellationToken).ConfigureAwait(false);
        return range is null ? 0 : range.Last.Value + 1;
    }
}
