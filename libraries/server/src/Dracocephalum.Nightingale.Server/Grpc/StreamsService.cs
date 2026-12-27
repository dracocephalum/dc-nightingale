using System.Text.Json.Nodes;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Subscriptions;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The <c>Streams</c> service over the <see cref="IStreamStore"/> and the <see cref="IStoreTail"/>
/// of the call's tenant. It validates requests, keeps the contract's message order on
/// a read, and translates the store's domain exceptions into the contract's errors. It knows
/// nothing about the backend: revisions and positions arrive from the store already in the
/// contract's numbering. It serves plain streams, their metadata streams, <c>$all</c> and the
/// virtual streams, bounded and as subscriptions, the virtual streams under either numbering but
/// the data events by position only, and <c>$all</c> under a filter; and it sets and reads a
/// stream's metadata.
/// </summary>
/// <param name="stores">The backend's stores and tails, one per tenant; a call resolves those of the tenant it was authorized for.</param>
/// <param name="routers">The routers a subscription to a plain stream takes its live events through, one per tenant.</param>
/// <param name="timeProvider">The clock the progress notes are stamped with.</param>
/// <param name="options">The common settings: how far the host lets a stream be taken away.</param>
internal sealed class StreamsService(CallContext call, ITenantStores stores, StreamRouters routers, TimeProvider timeProvider, NightingaleOptionsBase options) : Streams.StreamsBase
{
    /// <summary>
    /// How many events one store call asks for. Small enough that a slow consumer never makes the
    /// server hold a large page in memory, large enough that a full read is not one call per event.
    /// </summary>
    public const int PageSize = 512;

    /// <summary>
    /// The most positions one scan of <c>$all</c> under a filter examines: what bounds a call
    /// over a stretch the filter keeps nothing of, and what a subscription's checkpoint advances
    /// by at most at a time.
    /// </summary>
    public const int ScanWindow = CatchUpSubscription.ScanWindow;

    /// <summary>
    /// After how many positions examined without an event to deliver a filtered subscription is
    /// sent a checkpoint, unless the filter says otherwise: the reference's window times its
    /// multiplier, sized for a scan window rather than for its batch of thirty-two.
    /// </summary>
    public const int DefaultCheckpointInterval = 1024;

    /// <inheritdoc/>
    public override async Task Read(ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        var scope = await call.AuthorizeOrRefuseAsync(Permission.ReadEvents, context.CancellationToken).ConfigureAwait(false);
        var store = stores.GetStreams(scope);
        var tail = stores.GetTail(scope);

        var described = StreamRequests.DescribeStream(request.Stream);
        var stream = described.Name;
        var all = described.Shape == StreamShape.All;
        var isVirtual = described.Shape == StreamShape.Virtual;
        var virtualStream = described.Virtual;
        EventFilter? filter = null;
        var checkpointInterval = DefaultCheckpointInterval;
        if (request.Filter is not null)
        {
            described.RequireSupport(StreamOperation.Filter);

            try
            {
                filter = request.Filter.ToEventFilter();
            }
            catch (ArgumentException exception)
            {
                throw NightingaleErrors.InvalidArgument(exception.Message);
            }

            if (request.Filter.CheckpointInterval > 0)
            {
                checkpointInterval = (int)Math.Min(request.Filter.CheckpointInterval, int.MaxValue);
            }
        }

        // The kind of position the request states is the stream's own or, for a virtual stream,
        // ordinals; one the stream is not read in is refused before anything is read.
        var ordinal = described.ResolveKind(request.StreamPositionKind.ToStreamPositionKind()) == StreamPositionKind.Ordinal;
        if (ordinal && !store.OrdinalsEnabled)
        {
            throw NightingaleErrors.OrdinalsNotEnabled(stream);
        }

        // Nothing numbered meanwhile: refused with the reason rather than served what was numbered
        // before, or left waiting for what will not come.
        if (ordinal && tail.NumberingStopped is { } stopped && NightingaleErrors.TryTranslate(stopped, out var refused))
        {
            throw refused;
        }

        var direction = request.Direction.ToDirection();
        if (request.FromCase == ReadRequest.FromOneofCase.Position && request.Position < 0)
        {
            throw NightingaleErrors.InvalidArgument("A position is never negative.");
        }

        var cancellationToken = context.CancellationToken;
        switch (request.ModeCase)
        {
            case ReadRequest.ModeOneofCase.Count when request.Count > 0:
                if (all)
                {
                    await ReadAllBounded(store, tail, request, direction, filter, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else if (ordinal)
                {
                    await ReadOrdinalBounded(store, virtualStream, request, direction, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else if (isVirtual)
                {
                    await ReadVirtualBounded(store, tail, virtualStream, request, direction, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await ReadStreamBounded(store, stream, request, direction, responseStream, cancellationToken).ConfigureAwait(false);
                }

                return;
            case ReadRequest.ModeOneofCase.Subscription:
                if (direction == Direction.Backwards)
                {
                    throw NightingaleErrors.InvalidArgument("A subscription reads forwards.");
                }

                if (all && filter is not null)
                {
                    await SubscribeAllFiltered(store, tail, routers.For(scope), request, filter, checkpointInterval, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else if (all)
                {
                    await SubscribeAll(store, tail, routers.For(scope), request, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else if (ordinal)
                {
                    try
                    {
                        await SubscribeOrdinal(store, tail, virtualStream, request, responseStream, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OrdinalSequencerException stoppedLater) when (NightingaleErrors.TryTranslate(stoppedLater, out var status))
                    {
                        // The sequencer stopped while the subscription waited on it: the call
                        // ends with the reason, a fault to retry after a back-off.
                        throw status;
                    }
                }
                else if (isVirtual)
                {
                    await SubscribeVirtual(store, tail, routers.For(scope), virtualStream, request, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await SubscribeStream(store, routers.For(scope), stream, request, responseStream, cancellationToken).ConfigureAwait(false);
                }

                return;
            default:
                throw NightingaleErrors.InvalidArgument("A read needs a positive count.");
        }
    }

    /// <inheritdoc/>
    public override async Task<AppendResponse> Append(IAsyncStreamReader<AppendRequest> requestStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false));

        if (!await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false)
            || requestStream.Current.ContentCase != AppendRequest.ContentOneofCase.Options)
        {
            throw NightingaleErrors.InvalidArgument("The first message of an append carries the options.");
        }

        var appendOptions = requestStream.Current.Options;
        var stream = StreamRequests.DescribeStream(appendOptions.Stream, StreamOperation.Append).Name;
        var expected = ToStreamState(appendOptions.ExpectedRevision);

        var events = new List<EventData>();
        while (await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false))
        {
            if (requestStream.Current.ContentCase != AppendRequest.ContentOneofCase.Event)
            {
                throw NightingaleErrors.InvalidArgument("After the options, every message of an append carries one event.");
            }

            // Refused at the first event too many, before the rest is received or anything is
            // written: an append is held in full until it is stored.
            if (events.Count == options.MaxEventsPerAppend)
            {
                throw NightingaleErrors.AppendSizeExceeded(stream, options.MaxEventsPerAppend);
            }

            events.Add(ToCheckedEventData(requestStream.Current.Event));
        }

        if (events.Count == 0)
        {
            throw NightingaleErrors.InvalidArgument("An append carries at least one event.");
        }

        try
        {
            var result = await store.AppendAsync(stream, expected, events, context.CancellationToken).ConfigureAwait(false);
            return new AppendResponse { Revision = result.Revision, Sequence = result.Sequence };
        }
        catch (RevisionConflictException conflict)
        {
            throw NightingaleErrors.RevisionConflict(conflict);
        }
        catch (StreamDeletedException deleted)
        {
            throw NightingaleErrors.StreamDeleted(deleted.Stream);
        }
        catch (AppendSizeExceededException)
        {
            // The store refused what the limit let through: the limit is set above what this
            // version of the store takes. The caller is told the same thing either way.
            throw NightingaleErrors.AppendSizeExceeded(stream, options.MaxEventsPerAppend);
        }
        catch (ValueTooLongException tooLong) when (tooLong.What == ValueTooLongException.StreamName)
        {
            throw NightingaleErrors.InvalidStreamName(stream, "it is longer than the store holds");
        }
        catch (ValueTooLongException tooLong)
        {
            throw NightingaleErrors.InvalidArgument(tooLong.Message);
        }
    }

    /// <inheritdoc/>
    public override async Task<AppendToStreamsResponse> AppendToStreams(IAsyncStreamReader<AppendToStreamsRequest> requestStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false));

        // The parts as they arrive: a header opens a stream's events, which run until the next
        // part that is not an event. Held in full until stored, so the count is refused at the
        // first event too many, before the rest is received.
        var appends = new List<StreamAppend>();
        var checks = new List<StreamCheck>();
        (string Stream, StreamState ExpectedState, List<EventData> Events)? open = null;
        var eventCount = 0;
        void Close()
        {
            if (open is { } stream)
            {
                appends.Add(new StreamAppend.OfEvents(stream.Stream, stream.ExpectedState, stream.Events));
                open = null;
            }
        }

        while (await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false))
        {
            var part = requestStream.Current;
            switch (part.ContentCase)
            {
                case AppendToStreamsRequest.ContentOneofCase.Stream:
                    Close();
                    open = (StreamRequests.DescribeStream(part.Stream.Stream, StreamOperation.Append).Name, ToStreamState(part.Stream.ExpectedRevision), []);
                    break;
                case AppendToStreamsRequest.ContentOneofCase.Event when open is { } stream:
                    if (eventCount == options.MaxEventsPerAppend)
                    {
                        throw NightingaleErrors.AppendSizeExceeded(stream.Stream, options.MaxEventsPerAppend);
                    }

                    stream.Events.Add(ToCheckedEventData(part.Event));
                    eventCount++;
                    break;
                case AppendToStreamsRequest.ContentOneofCase.Event:
                    throw NightingaleErrors.InvalidArgument("An event of an append to several streams follows the header of its stream.");
                case AppendToStreamsRequest.ContentOneofCase.Metadata:
                    Close();
                    appends.Add(new StreamAppend.OfMetadata(StreamRequests.DescribeStream(part.Metadata.Stream, StreamOperation.Metadata).Name, ToStreamState(part.Metadata.ExpectedRevision), ToStreamMetadata(part.Metadata.Metadata)));
                    break;
                case AppendToStreamsRequest.ContentOneofCase.Check:
                    Close();
                    if (checks.Count == options.MaxEventsPerAppend)
                    {
                        throw NightingaleErrors.InvalidArgument($"An append to several streams carries at most {options.MaxEventsPerAppend} checks.");
                    }

                    checks.Add(new StreamCheck(StreamRequests.DescribeStream(part.Check.Stream, StreamOperation.Append).Name, ToStreamState(part.Check.ExpectedRevision)));
                    break;
                default:
                    throw NightingaleErrors.InvalidArgument("Every message of an append to several streams carries a stream's header, an event, a metadata set or a check.");
            }
        }

        Close();
        var problems = StreamAppends.FindProblems(appends, checks);
        if (problems.Count > 0)
        {
            throw NightingaleErrors.InvalidArgument(string.Join(" ", problems));
        }

        try
        {
            var results = await store.AppendToStreamsAsync(appends, checks, context.CancellationToken).ConfigureAwait(false);
            var response = new AppendToStreamsResponse();
            response.Appended.AddRange(results.Select(result => new AppendedStream { Stream = result.Stream, Revision = result.Revision, Sequence = result.Sequence }));
            return response;
        }
        catch (StreamConflictsException conflicts)
        {
            throw NightingaleErrors.StreamConflicts(conflicts);
        }
        catch (StreamDeletedException deleted)
        {
            throw NightingaleErrors.StreamDeleted(deleted.Stream);
        }
        catch (AppendSizeExceededException exceeded)
        {
            throw NightingaleErrors.AppendSizeExceeded(exceeded.Stream, options.MaxEventsPerAppend);
        }
        catch (ValueTooLongException tooLong) when (tooLong.What == ValueTooLongException.StreamName)
        {
            throw NightingaleErrors.InvalidArgument("A stream name is longer than the store holds.");
        }
        catch (ValueTooLongException tooLong)
        {
            throw NightingaleErrors.InvalidArgument(tooLong.Message);
        }
    }

    /// <inheritdoc/>
    public override async Task<ResetResponse> Reset(ResetRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        // A write of metadata, authorized as a set of it is: it hides, removes nothing, and is
        // undone by setting the metadata, so no deletion level stands in its way.
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false));
        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.Reset).Name;
        var result = await RunDeletionAsync(stream, () => store.ResetAsync(stream, ToStreamState(request.ExpectedRevision), context.CancellationToken)).ConfigureAwait(false);
        return new ResetResponse { Revision = result.Revision, Sequence = result.Sequence };
    }

    /// <inheritdoc/>
    public override async Task<ArchiveResponse> Archive(ArchiveRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false));

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.Archive).Name;
        RequireDeletionLevel(stream, DeletionLevel.Archive);
        return await RunDeletionAsync(stream, async () =>
        {
            await store.ArchiveAsync(stream, ToStreamState(request.ExpectedRevision), context.CancellationToken).ConfigureAwait(false);
            return new ArchiveResponse();
        }).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override async Task<DeleteResponse> Delete(DeleteRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false));

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.Delete).Name;
        RequireDeletionLevel(stream, DeletionLevel.Delete);
        return await RunDeletionAsync(stream, async () =>
        {
            await store.DeleteAsync(stream, ToStreamState(request.ExpectedRevision), context.CancellationToken).ConfigureAwait(false);
            return new DeleteResponse();
        }).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override async Task<GetStreamMetadataResponse> GetStreamMetadata(GetStreamMetadataRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.ReadEvents, context.CancellationToken).ConfigureAwait(false));

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.Metadata).Name;
        var result = await store.GetStreamMetadataAsync(stream, context.CancellationToken).ConfigureAwait(false);
        var response = new GetStreamMetadataResponse { Metadata = result.Metadata.ToWire(), Reset = result.Reset };
        if (result.ExpectedState.Revision is { } revision)
        {
            response.Revision = revision;
        }

        return response;
    }

    /// <inheritdoc/>
    public override async Task<SetStreamMetadataResponse> SetStreamMetadata(SetStreamMetadataRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false));

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.Metadata).Name;
        var expected = ToStreamState(request.ExpectedRevision);
        StreamMetadata metadata;
        try
        {
            metadata = request.Metadata.ToStreamMetadata();
            metadata.Validate();
        }
        catch (System.Text.Json.JsonException)
        {
            throw NightingaleErrors.InvalidArgument("Custom stream metadata is a JSON object.");
        }
        catch (ArgumentException invalid)
        {
            throw NightingaleErrors.InvalidArgument(invalid.Message);
        }

        try
        {
            var result = await store.SetStreamMetadataAsync(stream, expected, metadata, context.CancellationToken).ConfigureAwait(false);
            return new SetStreamMetadataResponse { Revision = result.Revision, Sequence = result.Sequence };
        }
        catch (RevisionConflictException conflict)
        {
            throw NightingaleErrors.RevisionConflict(conflict);
        }
    }

    private static StreamState ToStreamState(long expectedRevision)
    {
        try
        {
            return StreamState.FromInt64(expectedRevision);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw NightingaleErrors.InvalidArgument("The expected revision is neither a revision nor a named state.");
        }
    }

    /// <inheritdoc/>
    public override async Task<GetStreamCapabilitiesResponse> GetStreamCapabilities(GetStreamCapabilitiesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var store = stores.GetStreams(await call.AuthorizeOrRefuseAsync(Permission.ReadEvents, context.CancellationToken).ConfigureAwait(false));

        var described = StreamRequests.DescribeStream(request.Stream);
        var response = new GetStreamCapabilitiesResponse { DefaultPositionKind = described.PositionKind.ToWire() };
        response.SupportedPositionKinds.Add(response.DefaultPositionKind);
        if (described.Supports(StreamOperation.ReadByOrdinal) && store.OrdinalsEnabled)
        {
            response.SupportedPositionKinds.Add(StreamPositionKind.Ordinal.ToWire());
        }

        // What the caller may do is asked of the authorizer, the one place that decides it, for
        // the permission each operation takes.
        response.CanAppend = described.Supports(StreamOperation.Append)
            && await call.IsAuthorizedAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false);
        var mayManage = options.Deletion.Allowed >= DeletionLevel.Archive
            && await call.IsAuthorizedAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);
        response.CanArchive = mayManage && described.Supports(StreamOperation.Archive);
        response.CanDelete = mayManage && described.Supports(StreamOperation.Delete) && options.Deletion.Allowed >= DeletionLevel.Delete;
        return response;
    }

    /// <summary>Refuses an operation the host's deletion level does not reach; each level allows what the levels below it allow.</summary>
    private void RequireDeletionLevel(string stream, DeletionLevel operation)
    {
        if (options.Deletion.Allowed < operation)
        {
            throw NightingaleErrors.DeletionDisabled(stream, operation, options.Deletion.Allowed);
        }
    }

    /// <summary>Runs a reset, an archive or a delete, translating the store's refusals into the contract's errors.</summary>
    private static async Task<T> RunDeletionAsync<T>(string stream, Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (StreamNotFoundException)
        {
            throw NightingaleErrors.StreamNotFound(stream);
        }
        catch (StreamDeletedException)
        {
            throw NightingaleErrors.StreamDeleted(stream);
        }
        catch (RevisionConflictException conflict)
        {
            throw NightingaleErrors.RevisionConflict(conflict);
        }
    }

    /// <summary>An event as proposed, read and checked: a type, an id in its canonical form, metadata that is a JSON object, and bodies as <see cref="CheckBodies"/> has them.</summary>
    private static EventData ToCheckedEventData(ProposedEvent proposed)
    {
        if (string.IsNullOrEmpty(proposed.EventType))
        {
            throw NightingaleErrors.InvalidArgument("Every event needs a type.");
        }

        EventData eventData;
        try
        {
            eventData = proposed.ToEventData();
        }
        catch (FormatException)
        {
            throw NightingaleErrors.InvalidArgument("An event id is a UUID in its canonical form.");
        }
        catch (System.Text.Json.JsonException)
        {
            throw NightingaleErrors.InvalidArgument("Event metadata is a JSON object.");
        }

        CheckBodies(eventData);
        return eventData;
    }

    /// <summary>Stream metadata as sent, read; its settings are checked with the rest of the request.</summary>
    private static StreamMetadata ToStreamMetadata(Protocols.Grpc.V1.StreamMetadata metadata)
    {
        try
        {
            return metadata.ToStreamMetadata();
        }
        catch (System.Text.Json.JsonException)
        {
            throw NightingaleErrors.InvalidArgument("Custom stream metadata is a JSON object.");
        }
    }

    /// <summary>
    /// Checks what an event carries: JSON data, binary data or both, never neither, and a content
    /// type for the binary data only beside binary data, as a string. Neither body is parsed here;
    /// the JSON is the store's to read, and the binary data is nobody's.
    /// </summary>
    private static void CheckBodies(EventData eventData)
    {
        if (eventData.Data.IsEmpty && eventData.BinaryData.IsEmpty)
        {
            throw NightingaleErrors.InvalidArgument("An event carries JSON data, binary data, or both.");
        }

        if (eventData.Metadata is null || !eventData.Metadata.TryGetPropertyValue(MetadataKeys.BinaryContentType, out var contentType))
        {
            return;
        }

        if (eventData.BinaryData.IsEmpty)
        {
            throw NightingaleErrors.InvalidArgument($"{MetadataKeys.BinaryContentType} describes binary data, and the event carries none.");
        }

        if (contentType is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length == 0)
        {
            throw NightingaleErrors.InvalidArgument($"{MetadataKeys.BinaryContentType} is a media type, a non-empty string.");
        }
    }

    // Where the stream ends is on the wire as stream_last, left unset for a stream with no events.
    private static ReadResponse ConfirmedAt(string id, long? streamLast, StreamPositionKind kind)
    {
        var confirmed = new SubscriptionConfirmed { SubscriptionId = id, StreamPositionKind = kind.ToWire() };
        if (streamLast is { } last)
        {
            confirmed.StreamLast = last;
        }

        return new ReadResponse { Confirmed = confirmed };
    }

    // The range a bounded read opens with, in the kind of position the read is in.
    private static ReadResponse RangeOf(StreamPositionKind kind, long first, long last) =>
        new() { Range = new Protocols.Grpc.V1.StreamRange { First = first, Last = last, StreamPositionKind = kind.ToWire() } };

    private static ReadResponse CaughtUpAt(long? streamLast, DateTimeOffset at)
    {
        var caughtUp = new CaughtUp { At = Timestamp.FromDateTimeOffset(at) };
        if (streamLast is { } last)
        {
            caughtUp.StreamLast = last;
        }

        return new ReadResponse { CaughtUp = caughtUp };
    }

    private static ReadResponse CheckpointAt(long position, DateTimeOffset at) =>
        new() { Checkpoint = new Checkpoint { Position = position, At = Timestamp.FromDateTimeOffset(at) } };

    private static ReadResponse FellBehindAt(long streamLast, long behind, DateTimeOffset at) =>
        new() { FellBehind = new FellBehind { StreamLast = streamLast, EventsBehind = behind, At = Timestamp.FromDateTimeOffset(at) } };

    private static async Task ReadStreamBounded(IStreamStore store, string stream, ReadRequest request, Direction direction, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        long? from = request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position => request.Position,
            ReadRequest.FromOneofCase.Start => direction == Direction.Forwards ? null : 0,
            ReadRequest.FromOneofCase.End => direction == Direction.Backwards ? null : long.MaxValue,
            _ => null,
        };

        var remaining = request.Count;
        var first = true;
        while (remaining > 0)
        {
            var pageSize = (int)Math.Min(remaining, PageSize);
            var page = await ReadPage(store, stream, direction, from, pageSize, cancellationToken, eventual: true).ConfigureAwait(false);
            if (page is null)
            {
                await responseStream.WriteAsync(new ReadResponse { StreamNotFound = new StreamNotFound { Stream = stream } }, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (first)
            {
                await responseStream.WriteAsync(RangeOf(StreamPositionKind.Revision, page.StreamRange.First.Value, page.StreamRange.Last.Value), cancellationToken).ConfigureAwait(false);
                first = false;
            }

            foreach (var record in page.Events)
            {
                await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
            }

            remaining -= (ulong)page.Events.Count;
            if (page.Events.Count < pageSize)
            {
                return;
            }

            var last = page.Events[^1].Revision;
            if (direction == Direction.Backwards && last == 0)
            {
                return;
            }

            from = direction == Direction.Forwards ? last + 1 : last - 1;
        }
    }

    /// <summary>
    /// A bounded read of <c>$all</c> is a snapshot: the head is brought up to date once, before the
    /// first page, so an append that returned before the read is in it, and no page reads past it,
    /// so events committed during the read are not delivered.
    /// </summary>
    private static async Task ReadAllBounded(IStreamStore store, IStoreTail tail, ReadRequest request, Direction direction, EventFilter? filter, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var head = await tail.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var from = request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position => request.Position,
            ReadRequest.FromOneofCase.End => direction == Direction.Backwards ? head : head + 1,
            _ => direction == Direction.Forwards ? 0 : head,
        };

        await responseStream.WriteAsync(RangeOf(StreamPositionKind.Sequence, 0, head), cancellationToken).ConfigureAwait(false);
        var remaining = request.Count;
        if (filter is not null)
        {
            // Stretch by stretch to the end, whatever each keeps; the scan says how far it looked.
            while (remaining > 0 && head > 0 && (direction == Direction.Forwards ? from <= head : from >= 1))
            {
                var slice = await store.ScanAllAsync(filter, direction, from, head, ScanWindow, (int)Math.Min(remaining, PageSize), cancellationToken).ConfigureAwait(false);
                foreach (var record in slice.Events)
                {
                    await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                }

                remaining -= (ulong)slice.Events.Count;
                from = direction == Direction.Forwards ? slice.Through + 1 : slice.Through - 1;
            }

            return;
        }

        while (remaining > 0)
        {
            if (head == 0 || (direction == Direction.Forwards ? from > head : from <= 0))
            {
                return;
            }

            var pageSize = (int)Math.Min(remaining, PageSize);
            var page = await store.ReadAllAsync(direction, from, head, pageSize, cancellationToken).ConfigureAwait(false);
            foreach (var record in page)
            {
                await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
            }

            remaining -= (ulong)page.Count;
            if (page.Count < pageSize)
            {
                return;
            }

            from = direction == Direction.Forwards ? page[^1].Sequence + 1 : page[^1].Sequence - 1;
        }
    }

    /// <summary>
    /// A subscription to a plain stream: confirm with the head, deliver what is there, say so, then
    /// deliver what the router brings, in revision order, saying so after each batch. A stream that
    /// does not exist yet is confirmed with no head and waited for. The router is followed before
    /// the first read, so an event the read does not see yet is one the router brings; what the
    /// router brings ahead of the next revision, or a lapse for leaving too much unread, means the
    /// stream is read again from where the delivery stands, under a fresh following.
    /// </summary>
    private async Task SubscribeStream(IStreamStore store, StreamRouter router, string stream, ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var liveOnly = request.FromCase == ReadRequest.FromOneofCase.End;
        var next = request.FromCase == ReadRequest.FromOneofCase.Position ? request.Position : 0;

        var following = router.Follow(stream);
        try
        {
            var page = await ReadPage(store, stream, Direction.Forwards, liveOnly ? long.MaxValue : next, PageSize, cancellationToken).ConfigureAwait(false);
            var head = page?.StreamRange.Last.Value;
            await responseStream.WriteAsync(ConfirmedAt(id, head, StreamPositionKind.Revision), cancellationToken).ConfigureAwait(false);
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
                        await responseStream.WriteAsync(FellBehindAt(page.StreamRange.Last.Value, page.StreamRange.Last.Value - Math.Max(next, page.StreamRange.First.Value) + 1, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                    }

                    foreach (var record in page.Events)
                    {
                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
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
                        page = await ReadPage(store, stream, Direction.Forwards, next, PageSize, cancellationToken).ConfigureAwait(false);
                    }
                }

                await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);

                var ahead = false;
                while (!ahead && await WaitForLiveAsync(following, cancellationToken).ConfigureAwait(false))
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

                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                        next = record.Revision + 1;
                        head = record.Revision;
                        delivered = true;
                    }

                    if (delivered && !ahead)
                    {
                        await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                    }
                }

                following.Dispose();
                following = router.Follow(stream);
                page = await ReadPage(store, stream, Direction.Forwards, next, PageSize, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            following.Dispose();
        }
    }

    /// <summary>Waits for the router to bring something; a stream deleted meanwhile is the contract's error, as it is on a read.</summary>
    private static async Task<bool> WaitForLiveAsync(StreamFollowing following, CancellationToken cancellationToken)
    {
        try
        {
            return await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (StreamDeletedException deleted)
        {
            throw NightingaleErrors.StreamDeleted(deleted.Stream);
        }
    }

    /// <summary>
    /// A subscription to <c>$all</c>: the same shape as a stream's, with the store's head as the
    /// bound of every catch-up page, then what the router brings, saying so after each batch with
    /// the last position delivered. Followed before the head is taken, so an event the catch-up
    /// does not see is one the router brings; what was delivered already is skipped. A lapse means
    /// catching up again from where the delivery stands, under a fresh following.
    /// </summary>
    private async Task SubscribeAll(IStreamStore store, IStoreTail tail, StreamRouter router, ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(StreamNames.All);
        try
        {
            // From the end means after now, so the head is brought up to date first; from anywhere
            // else the catch-up reads whatever the poller has seen and the router delivers the rest.
            var head = request.FromCase == ReadRequest.FromOneofCase.End ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var next = request.GetStartPosition(head);
            await responseStream.WriteAsync(ConfirmedAt(id, head, StreamPositionKind.Sequence), cancellationToken).ConfigureAwait(false);

            while (true)
            {
                var behind = false;
                while (head > 0 && next <= head)
                {
                    var page = await store.ReadAllAsync(Direction.Forwards, next, head, PageSize, cancellationToken).ConfigureAwait(false);
                    if (page.Count == PageSize && page[^1].Sequence < head && !behind)
                    {
                        behind = true;
                        await responseStream.WriteAsync(FellBehindAt(head, head - page[^1].Sequence, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                    }

                    foreach (var record in page)
                    {
                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                    }

                    next = page.Count < PageSize ? head + 1 : page[^1].Sequence + 1;
                }

                await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);

                while (await following.Events.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var delivered = false;
                    while (following.Events.TryRead(out var record))
                    {
                        if (record.Sequence < next)
                        {
                            continue;
                        }

                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                        next = record.Sequence + 1;
                        head = record.Sequence;
                        delivered = true;
                    }

                    if (delivered)
                    {
                        await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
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
    private async Task SubscribeAllFiltered(IStreamStore store, IStoreTail tail, StreamRouter router, ReadRequest request, EventFilter filter, int checkpointInterval, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(StreamNames.All);
        try
        {
            var head = request.FromCase == ReadRequest.FromOneofCase.End ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var next = request.GetStartPosition(head);
            await responseStream.WriteAsync(ConfirmedAt(id, head, StreamPositionKind.Sequence), cancellationToken).ConfigureAwait(false);

            // Positions examined since the last event delivered or checkpoint sent.
            var quiet = 0L;
            while (true)
            {
                while (head > 0 && next <= head)
                {
                    var slice = await store.ScanAllAsync(filter, Direction.Forwards, next, head, ScanWindow, PageSize, cancellationToken).ConfigureAwait(false);
                    foreach (var record in slice.Events)
                    {
                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                    }

                    quiet = slice.Events.Count > 0 ? slice.Through - slice.Events[^1].Sequence : quiet + slice.Through - next + 1;
                    next = slice.Through + 1;
                    if (quiet >= checkpointInterval)
                    {
                        await responseStream.WriteAsync(CheckpointAt(slice.Through, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                        quiet = 0;
                    }
                }

                await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);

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
                        if (filter.Matches(record.Stream, record.Type))
                        {
                            await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                            delivered = true;
                            quiet = 0;
                        }
                        else if (++quiet >= checkpointInterval)
                        {
                            await responseStream.WriteAsync(CheckpointAt(record.Sequence, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                            quiet = 0;
                        }
                    }

                    if (delivered)
                    {
                        await responseStream.WriteAsync(CaughtUpAt(head, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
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
    /// A bounded read of a virtual stream: a snapshot up to the refreshed global head, whose range
    /// are the stream's own first and last events. A virtual stream with no events reads as empty,
    /// with a range of zero, never as not found.
    /// </summary>
    private static async Task ReadVirtualBounded(IStreamStore store, IStoreTail tail, VirtualStreamName stream, ReadRequest request, Direction direction, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var head = await tail.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var range = await store.GetVirtualStreamRangeAsync(stream, head, cancellationToken).ConfigureAwait(false);
        await responseStream.WriteAsync(RangeOf(StreamPositionKind.Sequence, range?.First.Value ?? 0, range?.Last.Value ?? 0), cancellationToken).ConfigureAwait(false);
        if (range is null)
        {
            return;
        }

        var from = request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position => request.Position,
            ReadRequest.FromOneofCase.End => direction == Direction.Backwards ? range.Last.Value : range.Last.Value + 1,
            _ => direction == Direction.Forwards ? range.First.Value : range.Last.Value,
        };

        var remaining = request.Count;
        while (remaining > 0)
        {
            if (direction == Direction.Forwards ? from > range.Last.Value : from < range.First.Value)
            {
                return;
            }

            var pageSize = (int)Math.Min(remaining, PageSize);
            var page = await store.ReadVirtualAsync(stream, direction, from, head, pageSize, cancellationToken).ConfigureAwait(false);
            foreach (var record in page)
            {
                await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
            }

            remaining -= (ulong)page.Count;
            if (page.Count < pageSize)
            {
                return;
            }

            from = direction == Direction.Forwards ? page[^1].Sequence + 1 : page[^1].Sequence - 1;
        }
    }

    /// <summary>
    /// A subscription to a virtual stream: the shape of <c>$all</c>'s, over the predicate, which the
    /// router evaluates through the store too. The head it reports is always the stream's own
    /// last event, so a quiet category keeps a stable head while the store moves on, and an
    /// advance of the store that brings it nothing is silent.
    /// </summary>
    private async Task SubscribeVirtual(IStreamStore store, IStoreTail tail, StreamRouter router, VirtualStreamName stream, ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var following = router.Follow(stream.Name);
        try
        {
            var head = request.FromCase == ReadRequest.FromOneofCase.End ? await tail.RefreshAsync(cancellationToken).ConfigureAwait(false) : tail.Head;
            var range = await store.GetVirtualStreamRangeAsync(stream, head, cancellationToken).ConfigureAwait(false);
            var own = range?.Last.Value;
            var next = request.GetStartPosition(head);
            await responseStream.WriteAsync(ConfirmedAt(id, own, StreamPositionKind.Sequence), cancellationToken).ConfigureAwait(false);

            // The first catch-up always says it is done, even with nothing to deliver; a catch-up
            // after a lapse says so only when it delivered.
            var delivered = true;
            while (true)
            {
                var behind = false;
                while (head > 0 && next <= head)
                {
                    var page = await store.ReadVirtualAsync(stream, Direction.Forwards, next, head, PageSize, cancellationToken).ConfigureAwait(false);
                    if (page.Count == PageSize && !behind)
                    {
                        var rest = await store.CountVirtualAsync(stream, page[^1].Sequence, head, cancellationToken).ConfigureAwait(false);
                        if (rest > 0)
                        {
                            // The stream's own last under this head, read again: after a lapse the last
                            // event delivered is no longer where the stream ends.
                            behind = true;
                            var ends = (await store.GetVirtualStreamRangeAsync(stream, head, cancellationToken).ConfigureAwait(false))?.Last.Value ?? page[^1].Sequence;
                            await responseStream.WriteAsync(FellBehindAt(ends, rest + page.Count, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                        }
                    }

                    foreach (var record in page)
                    {
                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                        own = record.Sequence;
                        delivered = true;
                    }

                    next = page.Count < PageSize ? head + 1 : page[^1].Sequence + 1;
                }

                if (delivered)
                {
                    await responseStream.WriteAsync(CaughtUpAt(own, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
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

                        await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                        own = record.Sequence;
                        next = record.Sequence + 1;
                        delivered = true;
                    }

                    if (delivered)
                    {
                        await responseStream.WriteAsync(CaughtUpAt(own, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                    }
                }

                following.Dispose();
                following = router.Follow(stream.Name);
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
    /// A bounded read of a virtual stream by ordinal: a snapshot of what is numbered, whose range
    /// are the lowest and highest ordinal assigned. No head is refreshed, because ordinals are
    /// assigned in atomic batches after commit and every assigned one is readable; what the
    /// sequencer has not reached yet is not in the snapshot. A stream with nothing numbered reads
    /// as empty, with a range of zero.
    /// </summary>
    private static async Task ReadOrdinalBounded(IStreamStore store, VirtualStreamName stream, ReadRequest request, Direction direction, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var range = await store.GetOrdinalRangeAsync(stream, cancellationToken).ConfigureAwait(false);
        await responseStream.WriteAsync(RangeOf(StreamPositionKind.Ordinal, range?.First.Value ?? 0, range?.Last.Value ?? 0), cancellationToken).ConfigureAwait(false);
        if (range is null)
        {
            return;
        }

        var from = request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position => request.Position,
            ReadRequest.FromOneofCase.End => direction == Direction.Backwards ? range.Last.Value : range.Last.Value + 1,
            _ => direction == Direction.Forwards ? range.First.Value : range.Last.Value,
        };

        var remaining = request.Count;
        while (remaining > 0)
        {
            if (direction == Direction.Forwards ? from > range.Last.Value : from < range.First.Value)
            {
                return;
            }

            var pageSize = (int)Math.Min(remaining, PageSize);
            var page = await store.ReadByOrdinalAsync(stream, direction, from, pageSize, cancellationToken).ConfigureAwait(false);
            foreach (var record in page)
            {
                await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
            }

            remaining -= (ulong)page.Count;
            if (page.Count < pageSize)
            {
                return;
            }

            from = direction == Direction.Forwards ? page[^1].RequireOrdinal() + 1 : page[^1].RequireOrdinal() - 1;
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
    private async Task SubscribeOrdinal(IStreamStore store, IStoreTail tail, VirtualStreamName stream, ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("D");
        var observed = tail.Head;
        var range = await store.GetOrdinalRangeAsync(stream, cancellationToken).ConfigureAwait(false);
        var own = range?.Last.Value;
        var next = request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position => request.Position,
            ReadRequest.FromOneofCase.End => own is { } assigned ? assigned + 1 : 0,
            _ => 0,
        };
        await responseStream.WriteAsync(ConfirmedAt(id, own, StreamPositionKind.Ordinal), cancellationToken).ConfigureAwait(false);

        var delivered = true;
        while (true)
        {
            var behind = false;
            var numbered = tail.Numbered;
            while (true)
            {
                var page = await store.ReadByOrdinalAsync(stream, Direction.Forwards, next, PageSize, cancellationToken).ConfigureAwait(false);
                if (page.Count == 0)
                {
                    break;
                }

                if (page.Count == PageSize && !behind)
                {
                    // Ordinals are dense, so the distance to the highest assigned one is the count,
                    // holes included.
                    var head = (await store.GetOrdinalRangeAsync(stream, cancellationToken).ConfigureAwait(false))?.Last.Value;
                    if (head is { } highest && highest > page[^1].RequireOrdinal())
                    {
                        behind = true;
                        await responseStream.WriteAsync(FellBehindAt(highest, highest - next + 1, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                    }
                }

                foreach (var record in page)
                {
                    await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
                    own = record.RequireOrdinal();
                    delivered = true;
                }

                next = page[^1].RequireOrdinal() + 1;
                if (page.Count < PageSize)
                {
                    break;
                }
            }

            if (delivered)
            {
                await responseStream.WriteAsync(CaughtUpAt(own, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
                delivered = false;
            }

            // If everything up to the observed head was numbered before the read began, the read
            // saw it all and the next thing to wait for is an advance; otherwise the sequencer
            // is behind, and the next look follows its progress.
            observed = await tail.WaitForMoreNumberedAsync(numbered, observed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>One page of a plain stream; a bounded read accepts a view that may lag, a subscription does not.</summary>
    private static async Task<StreamSlice?> ReadPage(IStreamStore store, string stream, Direction direction, long? from, int count, CancellationToken cancellationToken, bool eventual = false)
    {
        try
        {
            return eventual
                ? await store.ReadEventualAsync(stream, direction, from, count, cancellationToken).ConfigureAwait(false)
                : await store.ReadAsync(stream, direction, from, count, cancellationToken).ConfigureAwait(false);
        }
        catch (StreamDeletedException deleted)
        {
            throw NightingaleErrors.StreamDeleted(deleted.Stream);
        }
    }
}
