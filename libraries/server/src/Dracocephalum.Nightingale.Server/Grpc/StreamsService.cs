using System.Runtime.CompilerServices;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The <c>Streams</c> service: the contract's calls on a stream, translated. It parses a request
/// into the domain's types, calls <see cref="StreamManager"/>, which holds every rule, and writes
/// the answer in the contract's messages, in the contract's order. The only refusals it makes
/// itself are of what does not parse and of what only this wire can say wrongly, a subscription
/// that reads backwards.
/// </summary>
/// <param name="manager">What holds every rule of a stream's calls; this service parses their requests and writes their answers.</param>
internal sealed class StreamsService(StreamManager manager) : Streams.StreamsBase
{
    /// <inheritdoc/>
    public override async Task Read(ReadRequest request, IServerStreamWriter<ReadResponse> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        switch (request.ModeCase)
        {
            case ReadRequest.ModeOneofCase.Count when request.Count > 0:
                await ReadBounded(request, responseStream, context.CancellationToken).ConfigureAwait(false);
                return;
            case ReadRequest.ModeOneofCase.Subscription:
                if (request.Direction.ToDirection() == Direction.Backwards)
                {
                    throw NightingaleErrors.InvalidArgument("A subscription reads forwards.");
                }

                await Subscribe(request, responseStream, context.CancellationToken).ConfigureAwait(false);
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
}
