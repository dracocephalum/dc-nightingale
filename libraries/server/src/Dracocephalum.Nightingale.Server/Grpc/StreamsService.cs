using System.Runtime.CompilerServices;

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
/// <param name="manager">What holds the rules of the calls that are not reads; this service parses their requests and writes their answers.</param>
/// <param name="stores">The backend's stores and tails, one per tenant; a call resolves those of the tenant it was authorized for.</param>
/// <param name="timeProvider">The clock the progress notes are stamped with.</param>
internal sealed class StreamsService(CallContext call, StreamManager manager, ITenantStores stores, TimeProvider timeProvider) : Streams.StreamsBase
{
    /// <summary>How many events one store call asks for.</summary>
    public const int PageSize = StreamManager.PageSize;

    /// <summary>
    /// The most positions one scan of <c>$all</c> under a filter examines: what bounds a call
    /// over a stretch the filter keeps nothing of, and what a subscription's checkpoint advances
    /// by at most at a time.
    /// </summary>
    public const int ScanWindow = CatchUpSubscription.ScanWindow;

    /// <summary>After how many positions examined without an event to deliver a filtered subscription is sent a checkpoint, unless it says otherwise.</summary>
    public const int DefaultCheckpointInterval = StreamManager.DefaultCheckpointInterval;

    /// <inheritdoc/>
    public override async Task Read(ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        if (request.ModeCase == ReadRequest.ModeOneofCase.Count && request.Count > 0)
        {
            await ReadBounded(request, responseStream, context.CancellationToken).ConfigureAwait(false);
            return;
        }

        var scope = await call.AuthorizeAsync(Permission.ReadEvents, context.CancellationToken).ConfigureAwait(false);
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
            described.Require(StreamOperation.Filter);

            filter = request.Filter.ToEventFilter();

            if (request.Filter.CheckpointInterval > 0)
            {
                checkpointInterval = (int)Math.Min(request.Filter.CheckpointInterval, int.MaxValue);
            }
        }

        // The kind of position the request states is the stream's own or, for a virtual stream,
        // ordinals; one the stream is not read in is refused before anything is read.
        var kind = described.ResolvePositionKind(request.StreamPositionKind.ToStreamPositionKind());
        var ordinal = kind == StreamPositionKind.Ordinal;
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
            case ReadRequest.ModeOneofCase.Subscription:
                if (direction == Direction.Backwards)
                {
                    throw NightingaleErrors.InvalidArgument("A subscription reads forwards.");
                }

                if (ordinal)
                {
                    // Where the sequencer stops while the subscription waits on it, the call ends
                    // with the reason, a fault to retry after a back-off.
                    await SubscribeOrdinal(store, tail, virtualStream, request, responseStream, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await Subscribe(request, responseStream, cancellationToken).ConfigureAwait(false);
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
        if (!await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false)
            || requestStream.Current.ContentCase != AppendRequest.ContentOneofCase.Options)
        {
            throw NightingaleErrors.InvalidArgument("The first message of an append carries the options.");
        }

        var appendOptions = requestStream.Current.Options;
        var result = await manager.AppendAsync(appendOptions.Stream, ToStreamState(appendOptions.ExpectedRevision), ReadEvents(requestStream, context.CancellationToken), context.CancellationToken).ConfigureAwait(false);
        return new AppendResponse { Revision = result.Revision, Sequence = result.Sequence };
    }

    /// <inheritdoc/>
    public override async Task<AppendToStreamsResponse> AppendToStreams(IAsyncStreamReader<AppendToStreamsRequest> requestStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(context);
        var results = await manager.AppendToStreamsAsync(ReadParts(requestStream, context.CancellationToken), context.CancellationToken).ConfigureAwait(false);
        var response = new AppendToStreamsResponse();
        response.Appended.AddRange(results.Select(result => new AppendedStream { Stream = result.Stream, Revision = result.Revision, Sequence = result.Sequence }));
        return response;
    }

    /// <inheritdoc/>
    public override async Task<ResetResponse> Reset(ResetRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await manager.ResetAsync(request.Stream, ToStreamState(request.ExpectedRevision), context.CancellationToken).ConfigureAwait(false);
        return new ResetResponse { Revision = result.Revision, Sequence = result.Sequence };
    }

    /// <inheritdoc/>
    public override async Task<ArchiveResponse> Archive(ArchiveRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        await manager.ArchiveAsync(request.Stream, ToStreamState(request.ExpectedRevision), context.CancellationToken).ConfigureAwait(false);
        return new ArchiveResponse();
    }

    /// <inheritdoc/>
    public override async Task<DeleteResponse> Delete(DeleteRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        await manager.DeleteAsync(request.Stream, ToStreamState(request.ExpectedRevision), context.CancellationToken).ConfigureAwait(false);
        return new DeleteResponse();
    }

    /// <inheritdoc/>
    public override async Task<GetStreamMetadataResponse> GetStreamMetadata(GetStreamMetadataRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await manager.GetMetadataAsync(request.Stream, context.CancellationToken).ConfigureAwait(false);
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
        var result = await manager.SetMetadataAsync(request.Stream, ToStreamState(request.ExpectedRevision), ToStreamMetadata(request.Metadata), context.CancellationToken).ConfigureAwait(false);
        return new SetStreamMetadataResponse { Revision = result.Revision, Sequence = result.Sequence };
    }

    /// <inheritdoc/>
    public override async Task<GetStreamCapabilitiesResponse> GetStreamCapabilities(GetStreamCapabilitiesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var capabilities = await manager.GetCapabilitiesAsync(request.Stream, context.CancellationToken).ConfigureAwait(false);
        var response = new GetStreamCapabilitiesResponse
        {
            DefaultPositionKind = capabilities.DefaultPositionKind.ToWire(),
            CanAppend = capabilities.CanAppend,
            CanArchive = capabilities.CanArchive,
            CanDelete = capabilities.CanDelete,
        };
        response.SupportedPositionKinds.AddRange(capabilities.SupportedPositionKinds.Select(kind => kind.ToWire()));
        return response;
    }

    /// <summary>
    /// A bounded read, written as the manager hands it over: the range it opens with, then each
    /// event. A plain stream that is not there is an answer on this wire and not a refusal.
    /// </summary>
    private async Task ReadBounded(ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var direction = request.Direction.ToDirection();
        var from = ToFrom(request, direction);

        ReadStreamResult read;
        try
        {
            read = await manager.ReadAsync(request.Stream, direction, from, (long)Math.Min(request.Count, long.MaxValue), request.Filter?.ToEventFilter(), cancellationToken).ConfigureAwait(false);
        }
        catch (StreamNotFoundException missing)
        {
            await responseStream.WriteAsync(new ReadResponse { StreamNotFound = new StreamNotFound { Stream = missing.Stream } }, cancellationToken).ConfigureAwait(false);
            return;
        }

        await responseStream.WriteAsync(RangeOf(read.PositionKind, read.Range?.First.Value ?? 0, read.Range?.Last.Value ?? 0), cancellationToken).ConfigureAwait(false);
        await foreach (var record in read.Events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            await responseStream.WriteEventAsync(record, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A subscription, written as the manager hands it over: each message in the wire's own.</summary>
    private async Task Subscribe(ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var checkpointInterval = request.Filter is { CheckpointInterval: > 0 } filter ? (int)Math.Min(filter.CheckpointInterval, int.MaxValue) : 0;
        var subscription = await manager.SubscribeAsync(request.Stream, ToFrom(request, Direction.Forwards), request.Filter?.ToEventFilter(), checkpointInterval, cancellationToken).ConfigureAwait(false);
        await foreach (var message in subscription.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            await responseStream.WriteAsync(ToResponse(message, subscription.PositionKind), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Where a request begins, as a position of the kind it states; where it says nothing, where its direction begins.</summary>
    private static StreamPosition ToFrom(ReadRequest request, Direction direction)
    {
        var kind = request.StreamPositionKind.ToStreamPositionKind();
        var start = StreamPosition.From(0, kind);
        StreamPosition end = StreamPosition.End;
        end = kind == StreamPositionKind.Any ? end : end.ToKind(kind);
        return request.FromCase switch
        {
            ReadRequest.FromOneofCase.Position when request.Position < 0 => throw NightingaleErrors.InvalidArgument("A position is never negative."),
            ReadRequest.FromOneofCase.Position => StreamPosition.From(request.Position, kind),
            ReadRequest.FromOneofCase.Start => start,
            ReadRequest.FromOneofCase.End => end,
            _ => direction == Direction.Forwards ? start : end,
        };
    }

    private static ReadResponse ToResponse(SubscriptionMessage message, StreamPositionKind kind) => message switch
    {
        SubscriptionMessage.Recorded recorded => new ReadResponse { Event = recorded.Record.ToRecordedEvent() },
        SubscriptionMessage.Confirmed confirmed => ConfirmedAt(confirmed.SubscriptionId, confirmed.StreamLast?.Value, kind),
        SubscriptionMessage.CaughtUp caughtUp => CaughtUpAt(caughtUp.StreamLast?.Value, caughtUp.At),
        SubscriptionMessage.FellBehind fellBehind => FellBehindAt(fellBehind.StreamLast.Value, fellBehind.EventsBehind, fellBehind.At),
        SubscriptionMessage.Checkpoint checkpoint => CheckpointAt(checkpoint.Position.Value, checkpoint.At),
        _ => throw new InvalidOperationException($"A subscription sent a message this wire has no words for: {message.GetType().Name}."),
    };

    /// <summary>The events of an append as they arrive, each read from its message.</summary>
    private static async IAsyncEnumerable<EventData> ReadEvents(IAsyncStreamReader<AppendRequest> requestStream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await requestStream.MoveNext(cancellationToken).ConfigureAwait(false))
        {
            if (requestStream.Current.ContentCase != AppendRequest.ContentOneofCase.Event)
            {
                throw NightingaleErrors.InvalidArgument("After the options, every message of an append carries one event.");
            }

            yield return ToEventData(requestStream.Current.Event);
        }
    }

    /// <summary>The parts of an append to several streams as they arrive, each read from its message.</summary>
    private static async IAsyncEnumerable<StreamAppendPart> ReadParts(IAsyncStreamReader<AppendToStreamsRequest> requestStream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await requestStream.MoveNext(cancellationToken).ConfigureAwait(false))
        {
            var part = requestStream.Current;
            yield return part.ContentCase switch
            {
                AppendToStreamsRequest.ContentOneofCase.Stream => new StreamAppendPart.OfStream(part.Stream.Stream, ToStreamState(part.Stream.ExpectedRevision)),
                AppendToStreamsRequest.ContentOneofCase.Event => new StreamAppendPart.OfEvent(ToEventData(part.Event)),
                AppendToStreamsRequest.ContentOneofCase.Metadata => new StreamAppendPart.OfMetadata(part.Metadata.Stream, ToStreamState(part.Metadata.ExpectedRevision), ToStreamMetadata(part.Metadata.Metadata)),
                AppendToStreamsRequest.ContentOneofCase.Check => new StreamAppendPart.OfCheck(part.Check.Stream, ToStreamState(part.Check.ExpectedRevision)),
                _ => throw NightingaleErrors.InvalidArgument("Every message of an append to several streams carries a stream's header, an event, a metadata set or a check."),
            };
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

    /// <summary>An event as proposed, read: an id in its canonical form and metadata that is a JSON object.</summary>
    private static EventData ToEventData(ProposedEvent proposed)
    {
        try
        {
            return WireConversions.ToEventData(proposed);
        }
        catch (FormatException)
        {
            throw NightingaleErrors.InvalidArgument("An event id is a UUID in its canonical form.");
        }
        catch (System.Text.Json.JsonException)
        {
            throw NightingaleErrors.InvalidArgument("Event metadata is a JSON object.");
        }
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
}
