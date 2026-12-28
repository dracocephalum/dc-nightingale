using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Subscriptions;

namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// What a caller may do with a stream, and the rules of doing it: who is authorized, what the
/// stream's shape supports, what the host's settings allow, and what an append may carry. It
/// knows no transport. A protocol's service parses a request into the types here, calls, and
/// writes the answer; it decides nothing itself.
/// </summary>
/// <param name="options">The host's settings.</param>
/// <param name="call">The call being served, which says who asks and for which tenant.</param>
/// <param name="stores">The stores of each tenant.</param>
/// <param name="routers">The routers a subscription takes its live events through, one per tenant.</param>
/// <param name="timeProvider">The clock a subscription's notes are stamped with.</param>
internal sealed class StreamManager(NightingaleOptionsBase options, CallContext call, ITenantStores stores, StreamRouters routers, TimeProvider timeProvider)
{
    /// <summary>
    /// How many events one store call asks for. Small enough that a slow consumer never makes the
    /// server hold a large page in memory, large enough that a full read is not one call per event.
    /// </summary>
    public const int PageSize = 512;

    /// <summary>The most positions one scan of <c>$all</c> under a filter examines, which bounds a call over a stretch the filter keeps nothing of.</summary>
    public const int ScanWindow = CatchUpSubscription.ScanWindow;

    /// <summary>
    /// After how many positions examined without an event to deliver a filtered subscription is
    /// sent a checkpoint, unless it says otherwise: the reference's window times its multiplier,
    /// sized for a scan window rather than for its batch of thirty-two.
    /// </summary>
    public const int DefaultCheckpointInterval = 1024;

    /// <summary>
    /// Appends events to a stream. The events are taken as they arrive and held in full until
    /// stored, so where the host set a limit the append is refused at the first event too many,
    /// before the rest is received or anything is written.
    /// </summary>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <param name="events">The events, in order.</param>
    /// <returns>Where the append ended.</returns>
    /// <exception cref="AppendSizeExceededException">The append carries more events than the host allows.</exception>
    /// <exception cref="ArgumentException">The append carries no event, or one that is not well formed.</exception>
    public async Task<AppendResult> AppendAsync(string stream, StreamState expected, IAsyncEnumerable<EventData> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Append).Name;

        var held = new List<EventData>();
        await foreach (var eventData in events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (options.MaxEventsPerAppend is { } limit && held.Count == limit)
            {
                throw new AppendSizeExceededException(name, limit);
            }

            held.Add(Check(eventData));
        }

        if (held.Count == 0)
        {
            throw new ArgumentException("An append carries at least one event.");
        }

        return await store.AppendAsync(name, expected, held, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Appends to several streams in one transaction, from the parts of the append as they arrive:
    /// a stream's header, then its events; a stream's metadata; a check of a stream that is not
    /// written. Held in full until stored, so the count is refused at the first event too many.
    /// </summary>
    /// <param name="parts">The parts, in order.</param>
    /// <returns>Where each stream's append ended, in the order the streams were given.</returns>
    /// <exception cref="AppendSizeExceededException">The append carries more events than the host allows.</exception>
    /// <exception cref="ArgumentException">The parts are not in order, or the append as a whole is not well formed.</exception>
    public async Task<IReadOnlyList<StreamAppendResult>> AppendToStreamsAsync(IAsyncEnumerable<StreamAppendPart> parts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));

        var appends = new List<StreamAppend>();
        var checks = new List<StreamCheck>();
        (string Stream, StreamState Expected, List<EventData> Events)? open = null;
        var eventCount = 0;
        void Close()
        {
            if (open is { } stream)
            {
                appends.Add(new StreamAppend.OfEvents(stream.Stream, stream.Expected, stream.Events));
                open = null;
            }
        }

        await foreach (var part in parts.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            switch (part)
            {
                case StreamAppendPart.OfStream header:
                    Close();
                    open = (StreamDescriptor.Parse(header.Name).Require(StreamOperation.Append).Name, header.Expected, []);
                    break;
                case StreamAppendPart.OfEvent { Data: var eventData } when open is { } stream:
                    if (options.MaxEventsPerAppend is { } limit && eventCount == limit)
                    {
                        throw new AppendSizeExceededException(stream.Stream, limit);
                    }

                    stream.Events.Add(Check(eventData));
                    eventCount++;
                    break;
                case StreamAppendPart.OfEvent:
                    throw new ArgumentException("An event of an append to several streams follows the header of its stream.");
                case StreamAppendPart.OfMetadata metadata:
                    Close();
                    appends.Add(new StreamAppend.OfMetadata(StreamDescriptor.Parse(metadata.Stream).Require(StreamOperation.Metadata).Name, metadata.Expected, metadata.Value));
                    break;
                case StreamAppendPart.OfCheck check:
                    Close();
                    if (options.MaxEventsPerAppend is { } mostChecks && checks.Count == mostChecks)
                    {
                        throw new ArgumentException($"An append to several streams carries at most {mostChecks} checks.");
                    }

                    checks.Add(new StreamCheck(StreamDescriptor.Parse(check.Stream).Require(StreamOperation.Append).Name, check.Expected));
                    break;
                default:
                    throw new ArgumentException("Every part of an append to several streams is a stream's header, an event, a metadata set or a check.");
            }
        }

        Close();
        var problems = StreamAppends.FindProblems(appends, checks);
        if (problems.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", problems));
        }

        return await store.AppendToStreamsAsync(appends, checks, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resets a stream: a write of metadata, authorized as a set of it is. It hides, removes
    /// nothing, and is undone by setting the metadata, so no deletion level stands in its way.
    /// </summary>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <returns>Where the write ended.</returns>
    public async Task<AppendResult> ResetAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Reset).Name;
        return await store.ResetAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Archives a stream, where the host's deletion level reaches archiving.</summary>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <exception cref="DeletionDisabledException">The host does not allow archiving.</exception>
    public async Task ArchiveAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Archive).Name;
        RequireDeletionLevel(name, DeletionLevel.Archive);
        await store.ArchiveAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes a stream, where the host's deletion level reaches deleting.</summary>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <exception cref="DeletionDisabledException">The host does not allow deleting.</exception>
    public async Task DeleteAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Delete).Name;
        RequireDeletionLevel(name, DeletionLevel.Delete);
        await store.DeleteAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets a stream's metadata.</summary>
    /// <returns>The metadata, and the state to expect of it in a set.</returns>
    public async Task<StreamMetadataResult> GetMetadataAsync(string stream, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Metadata).Name;
        return await store.GetStreamMetadataAsync(name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets a stream's metadata.</summary>
    /// <param name="expected">The state the stream's metadata is expected to be in.</param>
    /// <returns>Where the write ended.</returns>
    /// <exception cref="ArgumentException">A setting of the metadata is not one it may have.</exception>
    public async Task<AppendResult> SetMetadataAsync(string stream, StreamState expected, StreamMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Metadata).Name;
        metadata.Validate();
        return await store.SetStreamMetadataAsync(name, expected, metadata, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Says what a stream supports for this caller: the kinds of position it is read in, and
    /// whether the caller may append to it, archive it and delete it here.
    /// </summary>
    public async Task<StreamCapabilities> GetCapabilitiesAsync(string stream, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false));
        var described = StreamDescriptor.Parse(stream);
        var kinds = new List<StreamPositionKind> { described.PositionKind };
        if (described.Supports(StreamOperation.ReadByOrdinal) && store.OrdinalsEnabled)
        {
            kinds.Add(StreamPositionKind.Ordinal);
        }

        // What the caller may do is asked of the authorizer, the one place that decides it, for
        // the permission each operation takes.
        var canAppend = described.Supports(StreamOperation.Append)
            && await call.IsAuthorizedAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false);
        var mayManage = options.Deletion.Allowed >= DeletionLevel.Archive
            && await call.IsAuthorizedAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false);
        return new StreamCapabilities(
            described.PositionKind,
            kinds,
            canAppend,
            mayManage && described.Supports(StreamOperation.Archive),
            mayManage && described.Supports(StreamOperation.Delete) && options.Deletion.Allowed >= DeletionLevel.Delete);
    }

    /// <summary>
    /// Begins a bounded read of a stream: at most <paramref name="maxCount"/> events from
    /// <paramref name="from"/>, in one direction. The stream's range is found before the first
    /// event is handed over. A read of <c>$all</c> or of a virtual stream is a snapshot: by
    /// sequence the head is brought up to date once, so an append that returned before the read
    /// is in it, and no page reads past it, so events committed during the read are not
    /// delivered; by ordinal no head is refreshed, because ordinals are assigned in atomic
    /// batches after commit and every assigned one is readable. A plain stream is read as it
    /// stands at each page, in a view that may lag.
    /// </summary>
    /// <param name="direction">The direction to read in.</param>
    /// <param name="from">Where to begin, inclusive, in the reading direction; the end reads backwards from the last event. Of the stream's own kind where it states none, an ordinal for a virtual stream read by ordinal.</param>
    /// <param name="maxCount">The most events to read. Positive.</param>
    /// <param name="filter">What to keep of <c>$all</c>; <see langword="null"/> for everything, and for any other stream.</param>
    /// <returns>The read, begun: the range, then the events.</returns>
    /// <exception cref="StreamNotFoundException">A plain stream is not there.</exception>
    /// <exception cref="OrdinalsNotEnabledException">The read is by ordinal on a store without ordinals.</exception>
    public async Task<ReadStreamResult> ReadAsync(string stream, Direction direction, StreamPosition from, long maxCount, EventFilter? filter, CancellationToken cancellationToken)
    {
        if (maxCount <= 0)
        {
            throw new ArgumentException("A read needs a positive count.");
        }

        var scope = await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false);
        var store = stores.GetStreams(scope);
        var tail = stores.GetTail(scope);
        var described = StreamDescriptor.Parse(stream);
        var kind = RequireReadable(described, from.Kind, filter, store, tail);

        if (described.Shape is not (StreamShape.All or StreamShape.Virtual))
        {
            return await ReadPlainAsync(store, described.Name, direction, from, maxCount, cancellationToken).ConfigureAwait(false);
        }

        var head = kind == StreamPositionKind.Ordinal ? 0 : await tail.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var range = await store.GetRangeAsync(described, kind, head, cancellationToken).ConfigureAwait(false);
        return new ReadStreamResult(kind, range, range is null ? ReadNothing() : ReadAcrossStreams(store, described, kind, range, direction, from, head, maxCount, filter, cancellationToken));
    }

    /// <summary>
    /// Begins a subscription to a stream: its events from <paramref name="from"/>, in order and
    /// without end, with the notes that tell a client where it stands. Nothing is read until the
    /// subscription is.
    /// </summary>
    /// <param name="from">Where to begin, inclusive; the end for only what comes after. Of the stream's own kind where it states none, an ordinal for a virtual stream followed by ordinal.</param>
    /// <param name="filter">What to keep of <c>$all</c>; <see langword="null"/> for everything, and for any other stream.</param>
    /// <param name="checkpointInterval">Under a filter, after how many positions examined without an event to deliver a checkpoint is sent; zero or less for <see cref="DefaultCheckpointInterval"/>.</param>
    /// <returns>The subscription, to be read once.</returns>
    /// <exception cref="OrdinalsNotEnabledException">The subscription is by ordinal on a store without ordinals.</exception>
    public async Task<StreamSubscription> SubscribeAsync(string stream, StreamPosition from, EventFilter? filter, int checkpointInterval, CancellationToken cancellationToken)
    {
        var scope = await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false);
        var store = stores.GetStreams(scope);
        var described = StreamDescriptor.Parse(stream);
        var tail = stores.GetTail(scope);
        RequireReadable(described, from.Kind, filter, store, tail);
        return new StreamSubscription(store, tail, routers.For(scope), described, from, filter, checkpointInterval > 0 ? checkpointInterval : DefaultCheckpointInterval, timeProvider);
    }

    /// <summary>
    /// Checks what an event carries: a type; JSON data, binary data or both, never neither; and a
    /// content type for the binary data only beside binary data, as a string. Neither body is
    /// parsed here; the JSON is the store's to read, and the binary data is nobody's.
    /// </summary>
    private static EventData Check(EventData eventData)
    {
        if (string.IsNullOrEmpty(eventData.Type))
        {
            throw new ArgumentException("Every event needs a type.");
        }

        if (eventData.Data.IsEmpty && eventData.BinaryData.IsEmpty)
        {
            throw new ArgumentException("An event carries JSON data, binary data, or both.");
        }

        if (eventData.Metadata is null || !eventData.Metadata.TryGetPropertyValue(MetadataKeys.BinaryContentType, out var contentType))
        {
            return eventData;
        }

        if (eventData.BinaryData.IsEmpty)
        {
            throw new ArgumentException($"{MetadataKeys.BinaryContentType} describes binary data, and the event carries none.");
        }

        if (contentType is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length == 0)
        {
            throw new ArgumentException($"{MetadataKeys.BinaryContentType} is a media type, a non-empty string.");
        }

        return eventData;
    }

    /// <summary>
    /// A plain stream's read: its first page says whether the stream is there and where it ends,
    /// so it is read before the read is handed back, and the rest follows as it is asked for.
    /// </summary>
    private static async Task<ReadStreamResult> ReadPlainAsync(IStreamStore store, string stream, Direction direction, StreamPosition from, long maxCount, CancellationToken cancellationToken)
    {
        // No number is the stream's own first event forwards and its last backwards.
        long? start = from.IsEnd
            ? direction == Direction.Backwards ? null : long.MaxValue
            : from.IsStart
                ? direction == Direction.Forwards ? null : 0
                : from.Value;
        var pageSize = (int)Math.Min(maxCount, PageSize);
        var page = await store.ReadEventualAsync(stream, direction, start, pageSize, cancellationToken).ConfigureAwait(false)
            ?? throw new StreamNotFoundException(stream);
        return new ReadStreamResult(StreamPositionKind.Revision, page.StreamRange, ReadPlain(store, stream, direction, page, pageSize, maxCount, cancellationToken));
    }

    private static async IAsyncEnumerable<EventRecord> ReadPlain(IStreamStore store, string stream, Direction direction, StreamSlice first, int firstPageSize, long maxCount, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var page = first;
        var pageSize = firstPageSize;
        var remaining = maxCount;
        while (true)
        {
            foreach (var record in page.Events)
            {
                yield return record;
            }

            remaining -= page.Events.Count;
            if (remaining <= 0 || page.Events.Count < pageSize)
            {
                yield break;
            }

            var last = page.Events[^1].Revision;
            if (direction == Direction.Backwards && last == 0)
            {
                yield break;
            }

            pageSize = (int)Math.Min(remaining, PageSize);
            var next = await store.ReadEventualAsync(stream, direction, direction == Direction.Forwards ? last + 1 : last - 1, pageSize, cancellationToken).ConfigureAwait(false);
            if (next is null)
            {
                yield break;
            }

            page = next;
        }
    }

    private static async IAsyncEnumerable<EventRecord> ReadAcrossStreams(IStreamStore store, StreamDescriptor stream, StreamPositionKind kind, StreamRange range, Direction direction, StreamPosition from, long head, long maxCount, EventFilter? filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var first = range.First.Value;
        var last = range.Last.Value;
        var next = from.IsEnd
            ? direction == Direction.Backwards ? last : last + 1
            : from.IsStart && direction == Direction.Forwards
                ? first
                : from.Value;
        var remaining = maxCount;
        if (filter is not null)
        {
            // Stretch by stretch to the end, whatever each keeps; the scan says how far it looked.
            while (remaining > 0 && (direction == Direction.Forwards ? next <= last : next >= 1))
            {
                var slice = await store.ScanAllAsync(filter, direction, next, head, ScanWindow, (int)Math.Min(remaining, PageSize), cancellationToken).ConfigureAwait(false);
                foreach (var record in slice.Events)
                {
                    yield return record;
                }

                remaining -= slice.Events.Count;
                next = direction == Direction.Forwards ? slice.Through + 1 : slice.Through - 1;
            }

            yield break;
        }

        while (remaining > 0 && (direction == Direction.Forwards ? next <= last : next >= first))
        {
            var pageSize = (int)Math.Min(remaining, PageSize);
            var page = await store.ReadPageAsync(stream, kind, direction, next, head, pageSize, cancellationToken).ConfigureAwait(false);
            foreach (var record in page)
            {
                yield return record;
            }

            remaining -= page.Count;
            if (page.Count < pageSize)
            {
                yield break;
            }

            var reached = page[^1].GetPosition(kind).Value;
            next = direction == Direction.Forwards ? reached + 1 : reached - 1;
        }
    }

    private static async IAsyncEnumerable<EventRecord> ReadNothing()
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }

    /// <summary>
    /// Says the kind of position a read or a subscription is in, and refuses one the stream or
    /// the store does not serve: a filter on a stream that takes none, a kind the stream is not
    /// read in, ordinals on a store without them, or with their numbering stopped, where nothing
    /// new would come.
    /// </summary>
    private static StreamPositionKind RequireReadable(StreamDescriptor stream, StreamPositionKind stated, EventFilter? filter, IStreamStore store, IStoreTail tail)
    {
        if (filter is not null)
        {
            stream.Require(StreamOperation.Filter);
        }

        var kind = stream.ResolvePositionKind(stated);
        if (kind == StreamPositionKind.Ordinal)
        {
            if (!store.OrdinalsEnabled)
            {
                throw new OrdinalsNotEnabledException(stream.Name);
            }

            if (tail.NumberingStopped is { } stopped)
            {
                throw stopped;
            }
        }

        return kind;
    }

    /// <summary>Refuses an operation the host's deletion level does not reach; each level allows what the levels below it allow.</summary>
    private void RequireDeletionLevel(string stream, DeletionLevel operation)
    {
        if (options.Deletion.Allowed < operation)
        {
            throw DeletionDisabledException.ForOperation(stream, operation.ToString(), options.Deletion.Allowed.ToString());
        }
    }
}
