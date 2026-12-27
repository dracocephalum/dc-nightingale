using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Client;

/// <summary>
/// The client of one stream, got from <see cref="NightingaleClient.GetStream"/> and then worked
/// with: a plain stream, <c>$all</c> or a virtual stream, by its name. It is a name and the
/// connection, so getting one asks the server nothing and there is nothing to close. Every
/// operation is here whatever the stream; the client holds no rule about which kind of stream
/// does what, and one a stream does not take is the server's refusal, a
/// <see cref="NotSupportedException"/>. Thread-safe.
/// </summary>
public sealed class StreamClient
{
    private readonly NightingaleClient _client;
    private readonly Streams.StreamsClient _streams;

    internal StreamClient(NightingaleClient client, Streams.StreamsClient streams, string name)
    {
        _client = client;
        _streams = streams;
        Name = name;
    }

    /// <summary>Gets the stream's name, as it was given.</summary>
    public string Name { get; }

    /// <summary>Appends events to the stream atomically under an expected state.</summary>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="events">The events, in order.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the last event written; the next append expects that revision.</returns>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    /// <exception cref="StreamDeletedException">The stream was deleted.</exception>
    /// <exception cref="ArgumentException">The server rejected the request as invalid.</exception>
    /// <exception cref="NotSupportedException">The stream is not one that is appended to.</exception>
    public async Task<AppendResult> AppendAsync(StreamState expected, IEnumerable<EventData> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);

        try
        {
            using var call = _streams.Append(cancellationToken: cancellationToken);
            try
            {
                await call.RequestStream.WriteAsync(
                    new AppendRequest { Options = new AppendOptions { Stream = Name, ExpectedRevision = expected.ToInt64() } },
                    cancellationToken).ConfigureAwait(false);
                foreach (var eventData in events)
                {
                    await call.RequestStream.WriteAsync(new AppendRequest { Event = eventData.ToProposedEvent() }, cancellationToken).ConfigureAwait(false);
                }

                await call.RequestStream.CompleteAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
            {
                // The server refused the append part way, at an event it would not take, and ended
                // the call; writing to an ended call fails without the reason, which the response
                // below carries.
            }

            var response = await call.ResponseAsync.ConfigureAwait(false);
            return new AppendResult(response.Revision, response.Sequence);
        }
        catch (RpcException exception)
        {
            throw NightingaleErrorMapping.ToException(exception);
        }
    }

    /// <summary>
    /// Reads the stream. The call starts immediately; the result reports the stream's state and
    /// range before any event and streams the events after. A virtual stream is read by ordinal
    /// where <paramref name="from"/> is one, as <c>StreamPosition.Ordinal.Start</c>: the range and
    /// each event's ordinal are then its dense numbers; the server refuses that on a store
    /// initialized without ordinals. The range of <c>$all</c> ends at the last event there is and
    /// is null when there are none, and <c>$all</c> never reads as a missing stream.
    /// </summary>
    /// <param name="direction">The direction to read in.</param>
    /// <param name="from">Where to begin, inclusive, in the reading direction; of the stream's kind where it states none.</param>
    /// <param name="maxCount">The most events to return.</param>
    /// <param name="filter">What to keep, by stream name or event type; everything when null. <c>$all</c> takes one, and the server refuses it on another stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The read in progress.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The count is not positive.</exception>
    public ReadStreamResult ReadAsync(Direction direction, StreamPosition from, long maxCount = long.MaxValue, EventFilter? filter = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        var request = new ReadRequest { Stream = Name, Direction = direction.ToWire(), Count = (ulong)maxCount, Filter = filter?.ToWire() };
        request.SetFrom(from);
        return new ReadStreamResult(Name, _streams.Read(request, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Subscribes to the stream: every event from <paramref name="from"/> to the stream's last, a
    /// caught-up note, then every event as it is appended, until the subscription is disposed. A
    /// stream that does not exist yet is waited for. A virtual stream is followed by ordinal where
    /// <paramref name="from"/> is one, as <c>StreamPosition.Ordinal.End</c>: every number in the
    /// conversation is then its dense one; the server refuses that on a store initialized without
    /// ordinals. With a filter, only the events it keeps are delivered, and the server sends a
    /// checkpoint, in <see cref="StreamSubscription.Messages"/>, whenever it has examined
    /// <paramref name="checkpointInterval"/> positions without one to deliver, so a consumer's
    /// position advances over a quiet stretch and a resubscription from it reads nothing twice.
    /// </summary>
    /// <param name="from">Where to begin, inclusive; <see cref="StreamPosition.End"/> for only what comes after; of the stream's kind where it states none.</param>
    /// <param name="filter">What to keep, by stream name or event type; everything when null. <c>$all</c> takes one, and the server refuses it on another stream.</param>
    /// <param name="checkpointInterval">With a filter, after how many positions examined without an event to deliver a checkpoint is sent; 0 for the server's default.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subscription in progress.</returns>
    public StreamSubscription SubscribeAsync(StreamPosition from, EventFilter? filter = null, uint checkpointInterval = 0, CancellationToken cancellationToken = default)
    {
        var request = new ReadRequest { Stream = Name, Direction = ReadDirection.Forwards, Subscription = new SubscriptionOptions(), Filter = filter?.ToWire(checkpointInterval) };
        request.SetFrom(from);
        return new StreamSubscription(Name, _streams.Read(request, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Resets the stream, the reference client's delete: it reads as not found until its next
    /// append, which continues its revisions with every older event hidden from its reads.
    /// Nothing is removed, <c>$all</c> keeps the events, and the server allows it whatever its
    /// deletion level. Undone by setting the metadata twice: the first set brings the stream
    /// back, the second lowers its truncation.
    /// </summary>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the metadata event the reset wrote.</returns>
    /// <exception cref="StreamNotFoundException">The stream has neither events nor metadata.</exception>
    /// <exception cref="StreamDeletedException">The stream is archived.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public async Task<AppendResult> ResetAsync(StreamState expected, CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.ResetAsync(new ResetRequest { Stream = Name, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new AppendResult(response.Revision, response.Sequence);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Archives the stream: its events leave every read, <c>$all</c> included, and it cannot be
    /// appended to again; the rows stay in the store. Only when the server's deletion level is
    /// archive or delete; it is neither by default.
    /// </summary>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is archived.</returns>
    /// <exception cref="DeletionDisabledException">The server does not allow archiving.</exception>
    /// <exception cref="StreamNotFoundException">The stream has no events.</exception>
    /// <exception cref="StreamDeletedException">The stream was already archived.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public Task ArchiveAsync(StreamState expected, CancellationToken cancellationToken = default) =>
        NightingaleErrorMapping.CallAsync(async () => await _streams.ArchiveAsync(new ArchiveRequest { Stream = Name, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Deletes the stream for good: it and its events are removed and the name reads as one that
    /// never existed. Only when the server's deletion level is delete; it is not by default. Not
    /// the reference client's delete, which is a reset here.
    /// </summary>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is gone.</returns>
    /// <exception cref="DeletionDisabledException">The server does not allow deleting.</exception>
    /// <exception cref="StreamNotFoundException">The stream has no events.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public Task DeleteAsync(StreamState expected, CancellationToken cancellationToken = default) =>
        NightingaleErrorMapping.CallAsync(async () => await _streams.DeleteAsync(new DeleteRequest { Stream = Name, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Reads the stream's metadata as last set. A stream whose metadata was never set answers with
    /// <see cref="StreamState.NoStream"/> and <see cref="StreamMetadata.Empty"/>, whether or not it has events.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The metadata, and the state of the metadata stream that the next set expects.</returns>
    /// <exception cref="ArgumentException">The server rejected the name.</exception>
    public async Task<StreamMetadataResult> GetMetadataAsync(CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.GetStreamMetadataAsync(new GetStreamMetadataRequest { Stream = Name }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new StreamMetadataResult(Name, response.HasRevision ? StreamState.StreamRevision(response.Revision) : StreamState.NoStream, response.Metadata.ToStreamMetadata(), response.Reset);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets the stream's metadata, replacing what was set before as a whole. The expected state is
    /// that of the stream's metadata stream, never of the stream: <see cref="StreamState.NoStream"/>
    /// for the first set, then the state the last get returned or the revision the last set did.
    /// The stream need not exist. The server applies it to the stream's reads, and to where a
    /// subscription to the stream starts, from the next read on; never to <c>$all</c>, the virtual
    /// streams or events delivered live.
    /// </summary>
    /// <param name="expected">What the caller asserts about the metadata stream.</param>
    /// <param name="metadata">The metadata.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the metadata event; the next set expects that revision.</returns>
    /// <exception cref="RevisionConflictException">The metadata stream is not in the expected state.</exception>
    /// <exception cref="ArgumentException">The server rejected the metadata or the name; the message says why.</exception>
    public async Task<AppendResult> SetMetadataAsync(StreamState expected, StreamMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.SetStreamMetadataAsync(
                new SetStreamMetadataRequest { Stream = Name, ExpectedRevision = expected.ToInt64(), Metadata = metadata.ToWire() },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return new AppendResult(response.Revision, response.Sequence);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the server what the stream supports for this caller at this moment: the kinds of
    /// position it is read in, and whether the caller can append to it, archive it and delete it.
    /// Nothing is kept: each call asks again, so the answer is never stale and takes in what only
    /// the server knows, the store's ordinals, its deletion level and the caller's role. It is a
    /// snapshot and no promise, and a call made after it can still be refused; code that only
    /// reads and appends has no need of it.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the stream supports.</returns>
    /// <exception cref="ArgumentException">The server rejected the name.</exception>
    public async Task<StreamCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.GetStreamCapabilitiesAsync(new GetStreamCapabilitiesRequest { Stream = Name }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new StreamCapabilities(
                response.DefaultPositionKind.ToStreamPositionKind(),
                response.SupportedPositionKinds.Select(kind => kind.ToStreamPositionKind()).ToList(),
                response.CanAppend,
                response.CanArchive,
                response.CanDelete);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the client of a persistent subscription over this stream, by its name. Nothing is
    /// asked of the server: a subscription that is not there is the server's not-found on the
    /// first call made on its client, and <see cref="PersistentSubscriptionClient.CreateAsync"/>
    /// is how one comes to be.
    /// </summary>
    /// <param name="name">The persistent subscription's name, unique per stream.</param>
    /// <returns>The persistent subscription's client.</returns>
    /// <exception cref="ArgumentException">The name is empty.</exception>
    public PersistentSubscriptionClient GetPersistentSubscription(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new PersistentSubscriptionClient(_client, Name, name);
    }
}
