using System.Collections.Concurrent;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;

namespace Dracocephalum.Nightingale.Client;

/// <summary>
/// The client of a Nightingale server, shaped after the reference event-store client: append to a
/// stream under an expected state, read a stream, $all or a virtual stream in either direction,
/// subscribe to any of them, set and read a stream's metadata, and delete or tombstone a stream
/// where the server allows it. A failed call surfaces as a
/// domain exception when the server gave a reason, an argument exception when the request was at
/// fault, and the raw call exception otherwise. A persistent subscription runs in one server
/// instance at a time; when another instance answers that the persistent subscription runs elsewhere and says
/// where, the client goes there itself, once, the way the reference client follows a not-leader
/// answer, and keeps the connection for the next time. Thread-safe; one instance per server address.
/// </summary>
public sealed class NightingaleClient : IAsyncDisposable
{
    private readonly ConcurrentBag<GrpcChannel> _ownedChannels = [];
    private readonly ConcurrentDictionary<Uri, PersistentSubscriptions.PersistentSubscriptionsClient> _owners = new();
    private readonly Func<Uri, CallInvoker> _redirects;
    private readonly NightingaleClientSettings? _settings;
    private readonly Streams.StreamsClient _streams;
    private readonly PersistentSubscriptions.PersistentSubscriptionsClient _persistent;

    /// <summary>Initializes a new instance of the <see cref="NightingaleClient"/> class from a connection string; the client owns its channels.</summary>
    /// <param name="connectionString">The connection string, as <see cref="NightingaleClientSettings.Parse"/> reads it.</param>
    /// <exception cref="FormatException">The string is not a Nightingale connection string.</exception>
    public NightingaleClient(string connectionString)
        : this(NightingaleClientSettings.Parse(connectionString))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NightingaleClient"/> class that owns its channels.</summary>
    /// <param name="settings">How the server is reached.</param>
    public NightingaleClient(NightingaleClientSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        var channel = ClientChannels.Open(settings);
        _ownedChannels.Add(channel);
        var invoker = CreateInvoker(channel);
        _streams = new Streams.StreamsClient(invoker);
        _persistent = new PersistentSubscriptions.PersistentSubscriptionsClient(invoker);
        Management = new NightingaleManagement(invoker);
        _redirects = OpenOwnedChannel;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NightingaleClient"/> class over a channel or
    /// invoker the caller owns and disposes, such as an in-process test server's.
    /// </summary>
    /// <param name="invoker">The call invoker.</param>
    /// <param name="redirects">Opens a connection to another instance when a persistent subscription runs there; a channel of this client's own by default.</param>
    internal NightingaleClient(CallInvoker invoker, Func<Uri, CallInvoker>? redirects = null)
    {
        ArgumentNullException.ThrowIfNull(invoker);
        _streams = new Streams.StreamsClient(invoker);
        _persistent = new PersistentSubscriptions.PersistentSubscriptionsClient(invoker);
        Management = new NightingaleManagement(invoker);
        _redirects = redirects ?? OpenOwnedChannel;
    }

    /// <summary>Gets the management calls: credentials and tenants, for an admin.</summary>
    public NightingaleManagement Management { get; }

    /// <summary>Appends events to a stream atomically under an expected state.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="events">The events, in order.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the last event written; the next append expects that revision.</returns>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    /// <exception cref="StreamDeletedException">The stream was deleted.</exception>
    /// <exception cref="ArgumentException">The server rejected the request as invalid.</exception>
    public async Task<AppendResult> AppendToStreamAsync(string stream, StreamState expected, IEnumerable<EventData> events, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentNullException.ThrowIfNull(events);

        try
        {
            using var call = _streams.Append(cancellationToken: cancellationToken);
            try
            {
                await call.RequestStream.WriteAsync(
                    new AppendRequest { Options = new AppendOptions { Stream = stream, ExpectedRevision = expected.ToInt64() } },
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
    /// Appends to several streams atomically, all or nothing, each under its own expected state:
    /// events for a stream, or a stream's metadata set. Checks name streams that are not written,
    /// and the append commits only if each is in the state given. The events are positioned stream
    /// by stream, in the order the appends are given.
    /// </summary>
    /// <param name="appends">The appends, in order; each stream written once.</param>
    /// <param name="checks">Conditions on streams not written; none when omitted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What each append wrote, in the order they were given.</returns>
    /// <exception cref="StreamConflictsException">Streams are not in the expected states, every one of them; nothing was written.</exception>
    /// <exception cref="StreamDeletedException">A stream written was deleted; nothing was written.</exception>
    /// <exception cref="ArgumentException">The server rejected the request as invalid, with every problem in the message.</exception>
    public async Task<IReadOnlyList<StreamAppendResult>> AppendToStreamsAsync(IEnumerable<StreamAppend> appends, IEnumerable<StreamCheck>? checks = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appends);

        try
        {
            using var call = _streams.AppendToStreams(cancellationToken: cancellationToken);
            try
            {
                foreach (var append in appends)
                {
                    switch (append)
                    {
                        case StreamAppend.OfEvents events:
                            await call.RequestStream.WriteAsync(
                                new AppendToStreamsRequest { Stream = new AppendStreamHeader { Stream = events.Stream, ExpectedRevision = events.ExpectedState.ToInt64() } },
                                cancellationToken).ConfigureAwait(false);
                            foreach (var eventData in events.Events)
                            {
                                await call.RequestStream.WriteAsync(new AppendToStreamsRequest { Event = eventData.ToProposedEvent() }, cancellationToken).ConfigureAwait(false);
                            }

                            break;
                        case StreamAppend.OfMetadata metadata:
                            await call.RequestStream.WriteAsync(
                                new AppendToStreamsRequest { Metadata = new AppendMetadata { Stream = metadata.Stream, ExpectedRevision = metadata.ExpectedState.ToInt64(), Metadata = metadata.Metadata.ToWire() } },
                                cancellationToken).ConfigureAwait(false);
                            break;
                    }
                }

                foreach (var check in checks ?? [])
                {
                    await call.RequestStream.WriteAsync(
                        new AppendToStreamsRequest { Check = new AppendCheck { Stream = check.Stream, ExpectedRevision = check.ExpectedState.ToInt64() } },
                        cancellationToken).ConfigureAwait(false);
                }

                await call.RequestStream.CompleteAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
            {
                // As for a single append: refused part way, the call ended, and the response below
                // carries the reason.
            }

            var response = await call.ResponseAsync.ConfigureAwait(false);
            return response.Appended.Select(appended => new StreamAppendResult(appended.Stream, appended.Revision, appended.Sequence)).ToList();
        }
        catch (RpcException exception)
        {
            throw NightingaleErrorMapping.ToException(exception);
        }
    }

    /// <summary>
    /// Reads a stream. The call starts immediately; the result reports the stream's state and range
    /// before any event and streams the events after. A virtual stream is read by ordinal where
    /// <paramref name="from"/> is one, as <c>StreamPosition.Ordinal.Start</c>: the range and each
    /// event's ordinal are then its dense numbers; the server refuses that on a store initialized
    /// without ordinals.
    /// </summary>
    /// <param name="direction">The direction to read in.</param>
    /// <param name="stream">The stream name.</param>
    /// <param name="from">Where to begin, inclusive, in the reading direction; of the stream's kind where it states none.</param>
    /// <param name="maxCount">The most events to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The read in progress.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The count is not positive.</exception>
    public ReadStreamResult ReadStreamAsync(Direction direction, string stream, StreamPosition from, long maxCount = long.MaxValue, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        return Read(direction, stream, from, maxCount, null, cancellationToken);
    }

    private ReadStreamResult Read(Direction direction, string stream, StreamPosition from, long maxCount, Filter? filter, CancellationToken cancellationToken)
    {
        var request = new ReadRequest { Stream = stream, Direction = direction.ToWire(), Count = (ulong)maxCount, Filter = filter };
        request.SetFrom(from);
        return new ReadStreamResult(stream, _streams.Read(request, cancellationToken: cancellationToken), cancellationToken);
    }

    private StreamSubscription Subscribe(string stream, StreamPosition from, Filter? filter, CancellationToken cancellationToken)
    {
        var request = new ReadRequest { Stream = stream, Direction = ReadDirection.Forwards, Subscription = new SubscriptionOptions(), Filter = filter };
        request.SetFrom(from);
        return new StreamSubscription(stream, _streams.Read(request, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Reads <c>$all</c>, every event in sequence order, or those a filter keeps. The range
    /// the result reports ends at the last event there is, and is null when there are none; the
    /// result never reports a missing stream.
    /// </summary>
    /// <param name="direction">The direction to read in.</param>
    /// <param name="from">Where to begin, inclusive, in the reading direction.</param>
    /// <param name="maxCount">The most events to return.</param>
    /// <param name="filter">What to keep, by stream name or event type; everything when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The read in progress.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The count is not positive.</exception>
    public ReadStreamResult ReadAllAsync(Direction direction, StreamPosition from, long maxCount = long.MaxValue, EventFilter? filter = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        return Read(direction, StreamNames.All, from, maxCount, filter?.ToWire(), cancellationToken);
    }

    /// <summary>
    /// Subscribes to a stream: every event from <paramref name="from"/> to the stream's last, a caught-up
    /// note, then every event as it is appended, until the subscription is disposed. A stream
    /// that does not exist yet is waited for. A virtual stream is followed by ordinal where
    /// <paramref name="from"/> is one, as <c>StreamPosition.Ordinal.End</c>: every number in the
    /// conversation is then its dense one; the server refuses that on a store initialized without
    /// ordinals.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="from">Where to begin, inclusive; <see cref="StreamPosition.End"/> for only what comes after; of the stream's kind where it states none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subscription in progress.</returns>
    public StreamSubscription SubscribeToStreamAsync(string stream, StreamPosition from, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        return Subscribe(stream, from, null, cancellationToken);
    }

    /// <summary>
    /// Subscribes to <c>$all</c>; see <see cref="SubscribeToStreamAsync"/>. With a filter, only the
    /// events it keeps are delivered, and the server sends a checkpoint, in
    /// <see cref="StreamSubscription.Messages"/>, whenever it has examined
    /// <paramref name="checkpointInterval"/> positions without one to deliver, so a consumer's
    /// position advances over a quiet stretch and a resubscription from it reads nothing twice.
    /// </summary>
    /// <param name="from">Where to begin, inclusive; <see cref="StreamPosition.End"/> for only what comes after.</param>
    /// <param name="filter">What to keep, by stream name or event type; everything when null.</param>
    /// <param name="checkpointInterval">After how many positions examined without an event to deliver a checkpoint is sent; 0 for the server's default.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subscription in progress.</returns>
    public StreamSubscription SubscribeToAllAsync(StreamPosition from, EventFilter? filter = null, uint checkpointInterval = 0, CancellationToken cancellationToken = default) =>
        Subscribe(StreamNames.All, from, filter?.ToWire(checkpointInterval), cancellationToken);

    /// <summary>
    /// Resets a stream, the reference client's delete: it reads as not found until its next
    /// append, which continues its revisions with every older event hidden from its reads.
    /// Nothing is removed, <c>$all</c> keeps the events, and the server allows it whatever its
    /// deletion level. Undone by setting the metadata twice: the first set brings the stream
    /// back, the second lowers its truncation.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the metadata event the reset wrote.</returns>
    /// <exception cref="StreamNotFoundException">The stream has neither events nor metadata.</exception>
    /// <exception cref="StreamDeletedException">The stream is archived.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public async Task<AppendResult> ResetStreamAsync(string stream, StreamState expected, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.ResetAsync(new ResetRequest { Stream = stream, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new AppendResult(response.Revision, response.Sequence);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Archives a stream: its events leave every read, <c>$all</c> included, and it cannot be
    /// appended to again; the rows stay in the store. Only when the server's deletion level is
    /// archive or delete; it is neither by default.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is archived.</returns>
    /// <exception cref="DeletionDisabledException">The server does not allow archiving.</exception>
    /// <exception cref="StreamNotFoundException">The stream has no events.</exception>
    /// <exception cref="StreamDeletedException">The stream was already archived.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public Task ArchiveStreamAsync(string stream, StreamState expected, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        return NightingaleErrorMapping.CallAsync(async () => await _streams.ArchiveAsync(new ArchiveRequest { Stream = stream, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Deletes a stream for good: it and its events are removed and the name reads as one that
    /// never existed. Only when the server's deletion level is delete; it is not by default. Not
    /// the reference client's delete, which is a reset here.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="expected">What the caller asserts about the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is gone.</returns>
    /// <exception cref="DeletionDisabledException">The server does not allow deleting.</exception>
    /// <exception cref="StreamNotFoundException">The stream has no events.</exception>
    /// <exception cref="RevisionConflictException">The stream is not in the expected state.</exception>
    public Task DeleteStreamAsync(string stream, StreamState expected, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        return NightingaleErrorMapping.CallAsync(async () => await _streams.DeleteAsync(new DeleteRequest { Stream = stream, ExpectedRevision = expected.ToInt64() }, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Reads a stream's metadata as last set. A stream whose metadata was never set answers with
    /// <see cref="StreamState.NoStream"/> and <see cref="StreamMetadata.Empty"/>, whether or not it has events.
    /// </summary>
    /// <param name="stream">The plain stream's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The metadata, and the state of the metadata stream that the next set expects.</returns>
    /// <exception cref="ArgumentException">The server rejected the name.</exception>
    public async Task<StreamMetadataResult> GetStreamMetadataAsync(string stream, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.GetStreamMetadataAsync(new GetStreamMetadataRequest { Stream = stream }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new StreamMetadataResult(stream, response.HasRevision ? StreamState.StreamRevision(response.Revision) : StreamState.NoStream, response.Metadata.ToStreamMetadata(), response.Reset);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets a stream's metadata, replacing what was set before as a whole. The expected state is
    /// that of the stream's metadata stream, never of the stream: <see cref="StreamState.NoStream"/>
    /// for the first set, then the revision the last get or set returned. The stream need not exist.
    /// The server applies it to the stream's reads, and to where a subscription to the stream starts,
    /// from the next read on; never to <c>$all</c>, the virtual streams or events delivered live.
    /// </summary>
    /// <param name="stream">The plain stream's name.</param>
    /// <param name="expected">What the caller asserts about the metadata stream.</param>
    /// <param name="metadata">The metadata.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The revision and sequence of the metadata event; the next set expects that revision.</returns>
    /// <exception cref="RevisionConflictException">The metadata stream is not in the expected state.</exception>
    /// <exception cref="ArgumentException">The server rejected the metadata or the name; the message says why.</exception>
    public async Task<AppendResult> SetStreamMetadataAsync(string stream, StreamState expected, StreamMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentNullException.ThrowIfNull(metadata);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _streams.SetStreamMetadataAsync(
                new SetStreamMetadataRequest { Stream = stream, ExpectedRevision = expected.ToInt64(), Metadata = metadata.ToWire() },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return new AppendResult(response.Revision, response.Sequence);
        }).ConfigureAwait(false);
    }

    /// <summary>Creates a persistent subscription over a stream, <c>$all</c> or a virtual stream.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name, unique per stream.</param>
    /// <param name="settings">The settings; the defaults when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the persistent subscription exists.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A persistent subscription with that name exists on the stream.</exception>
    /// <exception cref="ArgumentException">The stream is not read in the kind of position the settings' start states.</exception>
    /// <exception cref="NotSupportedException">The stream takes no persistent subscription, no filter, or no ordinals, and the settings ask for one.</exception>
    public Task CreatePersistentSubscriptionAsync(string stream, string name, PersistentSubscriptionSettings? settings = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var resolved = settings ?? PersistentSubscriptionSettings.Default;
        return NightingaleErrorMapping.CallAsync(async () => await _persistent.CreateAsync(new CreateRequest { Stream = stream, Name = name, Settings = resolved.ToWire() }, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Deletes a persistent subscription, its checkpoint and its parked messages.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the persistent subscription is gone.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public Task DeletePersistentSubscriptionAsync(string stream, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        return NightingaleErrorMapping.CallAsync(async () => await _persistent.DeleteAsync(new DeletePersistentSubscriptionRequest { Stream = stream, Name = name }, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Puts parked messages back in front of a persistent subscription: all of them, or the one at a position.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The parked message's position, or null for all.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were put back.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at that position.</exception>
    public async Task<int> ReplayParkedMessagesAsync(string stream, string name, StreamPosition? position = null, CancellationToken cancellationToken = default)
    {
        var request = BuildParkedRequest(stream, name, position, null);
        return await CallWithOwnerRedirectAsync(client => ReplayAsync(client, request, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes a persistent subscription's settings in place: its timeouts, its retry
    /// limit, its checkpoint bounds, its buffer size and its consumer limit, all taken from the
    /// settings given. Where the persistent subscription starts, and the kind of position that is, are fixed when
    /// it is created, so its start is not sent and stays as it is. A consumer connected to
    /// the persistent subscription is disconnected with <see cref="PersistentSubscriptionUpdatedException"/> and connects again
    /// under the new settings. When the persistent subscription runs in another instance that says where, the
    /// client makes the change there instead, once.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="settings">The settings to change to; its start is ignored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persistent subscription's settings after the change, with the start it has, of its kind.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<PersistentSubscriptionSettings> UpdatePersistentSubscriptionAsync(string stream, string name, PersistentSubscriptionSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(settings);
        var wire = settings.ToWire();
        wire.ClearStart();
        wire.StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Any;
        var request = new UpdateRequest { Stream = stream, Name = name, Settings = wire };
        return await CallWithOwnerRedirectAsync(client => UpdateAsync(client, request, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves every parked message below a position to the persistent subscription's outbox, to be delivered again
    /// ahead of the stream, as <see cref="ReplayParkedMessagesAsync"/> moves all or one.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="before">The position the replayed messages are below; of the persistent subscription's kind where it states none, and refused where it states another.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were put back.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<int> ReplayParkedMessagesBeforeAsync(string stream, string name, StreamPosition before, CancellationToken cancellationToken = default)
    {
        var request = BuildParkedRequest(stream, name, null, before);
        return await CallWithOwnerRedirectAsync(client => ReplayAsync(client, request, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes parked messages for good, so the persistent subscription never delivers them: all of them, or the
    /// one at a position. The events stay in their streams.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The position of the one message to remove, as its listing gives it; of the persistent subscription's kind where it states none; all of them when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at that position.</exception>
    public Task<int> SkipParkedMessagesAsync(string stream, string name, StreamPosition? position = null, CancellationToken cancellationToken = default)
    {
        var request = BuildParkedRequest(stream, name, position, null);
        return SkipAsync(request, cancellationToken);
    }

    /// <summary>Removes every parked message below a position for good.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="before">The position the removed messages are below; of the persistent subscription's kind where it states none, and refused where it states another.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public Task<int> SkipParkedMessagesBeforeAsync(string stream, string name, StreamPosition before, CancellationToken cancellationToken = default)
    {
        return SkipAsync(BuildParkedRequest(stream, name, null, before), cancellationToken);
    }

    /// <summary>
    /// Lists a persistent subscription's parked messages in the order of their numbers, a page at a time: which
    /// event each is, why it was parked and at which retry count.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="after">Only messages above this number, the last of the page before; from the first when null.</param>
    /// <param name="limit">The most messages to return, 1000 at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page; fewer than the limit means there are no more.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<IReadOnlyList<ParkedMessageInfo>> ListParkedMessagesAsync(string stream, string name, StreamPosition? after = null, int limit = 100, CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _persistent.ListParkedAsync(BuildPageRequest(stream, name, after, limit), cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Messages.Select(message => message.ToParkedMessageInfo(response.StreamPositionKind.ToStreamPositionKind())).ToList();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the messages on a persistent subscription's outbox the same way: parked messages a replay put back,
    /// not delivered yet.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="after">Only messages above this number, the last of the page before; from the first when null.</param>
    /// <param name="limit">The most messages to return, 1000 at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page; fewer than the limit means there are no more.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<IReadOnlyList<OutboxMessageInfo>> ListOutboxMessagesAsync(string stream, string name, StreamPosition? after = null, int limit = 100, CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _persistent.ListOutboxAsync(BuildPageRequest(stream, name, after, limit), cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Messages.Select(message => message.ToOutboxMessageInfo(response.StreamPositionKind.ToStreamPositionKind())).ToList();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Describes a persistent subscription: its settings, its checkpoint, what is parked
    /// and on its outbox, the last number of its stream, and where it runs. While a consumer is
    /// connected, the instance that runs the persistent subscription answers and adds what only it knows; when
    /// that is another instance that says where, the client asks there instead, once.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persistent subscription's description.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<PersistentSubscriptionInfo> GetPersistentSubscriptionInfoAsync(string stream, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var request = new GetInfoRequest { Stream = stream, Name = name };
        return await CallWithOwnerRedirectAsync(client => InfoAsync(client, request, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the persistent subscriptions, every one or those of one stream, each with
    /// what the store holds about it. A running persistent subscription's numbers are in the listing as the subscription
    /// last wrote them, a few seconds old; <see cref="GetPersistentSubscriptionInfoAsync"/> gives
    /// them as they are now, for one persistent subscription.
    /// </summary>
    /// <param name="stream">The stream whose persistent subscriptions are listed, or <see langword="null"/> for every subscription.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persistent subscriptions, ordered by stream and then by name.</returns>
    public async Task<IReadOnlyList<PersistentSubscriptionInfo>> ListPersistentSubscriptionsAsync(string? stream = null, CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _persistent.ListAsync(new ListRequest { Stream = stream ?? string.Empty }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.PersistentSubscriptions.Select(info => info.ToPersistentSubscriptionInfo()).ToList();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Connects to a persistent subscription as its consumer and waits for the server's
    /// confirmation; the subscription then streams the events, each to be acknowledged or refused.
    /// When the persistent subscription runs in another instance that says where, the client connects there
    /// instead, once.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="bufferSize">How many delivered, unacknowledged events to hold at once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The confirmed subscription.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ConsumerLimitReachedException">The persistent subscription already has its consumer.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">The persistent subscription runs in another instance that advertises no address, or the instance it named refused too.</exception>
    public async Task<PersistentSubscription> SubscribeToPersistentSubscriptionAsync(string stream, string name, int bufferSize = 10, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        return await CallWithOwnerRedirectAsync(client => OpenAsync(client, stream, name, bufferSize, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        foreach (var channel in _ownedChannels)
        {
            channel.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static async Task<PersistentSubscription> OpenAsync(PersistentSubscriptions.PersistentSubscriptionsClient client, string stream, string name, int bufferSize, CancellationToken cancellationToken)
    {
        var call = client.Read(cancellationToken: cancellationToken);
        var subscription = new PersistentSubscription(stream, name, call, cancellationToken);
        _ = subscription.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = stream, Name = name, BufferSize = bufferSize } });
        try
        {
            await subscription.Confirmed.ConfigureAwait(false);
            return subscription;
        }
        catch (Exception)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<PersistentSubscriptionSettings> UpdateAsync(PersistentSubscriptions.PersistentSubscriptionsClient client, UpdateRequest request, CancellationToken cancellationToken)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await client.UpdateAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Settings.ToPersistentSubscriptionSettings();
        }).ConfigureAwait(false);
    }

    // The parked messages a replay or a skip names: the one at a position, those below one, or all.
    private static ParkedMessagesRequest BuildParkedRequest(string stream, string name, StreamPosition? position, StreamPosition? before)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var request = new ParkedMessagesRequest { Stream = stream, Name = name };
        if (position is { } one)
        {
            request.Position = one.Value;
            request.StreamPositionKind = one.Kind.ToWire();
        }
        else if (before is { } below)
        {
            request.Before = below.Value;
            request.StreamPositionKind = below.Kind.ToWire();
        }
        else
        {
            request.All = new Google.Protobuf.WellKnownTypes.Empty();
        }

        return request;
    }

    private static ListMessagesRequest BuildPageRequest(string stream, string name, StreamPosition? after, int limit)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var request = new ListMessagesRequest { Stream = stream, Name = name, Limit = limit };
        if (after is { } position)
        {
            request.After = position.Value;
            request.StreamPositionKind = position.Kind.ToWire();
        }

        return request;
    }

    private async Task<int> SkipAsync(ParkedMessagesRequest request, CancellationToken cancellationToken)
    {
        // Asked of whichever instance answers, with no owner to follow: parked messages are rows
        // that any instance removes, so the server never refuses this call with an owner's address.
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _persistent.SkipParkedAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Skipped;
        }).ConfigureAwait(false);
    }

    private static async Task<PersistentSubscriptionInfo> InfoAsync(PersistentSubscriptions.PersistentSubscriptionsClient client, GetInfoRequest request, CancellationToken cancellationToken)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await client.GetInfoAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Info.ToPersistentSubscriptionInfo();
        }).ConfigureAwait(false);
    }

    private static async Task<int> ReplayAsync(PersistentSubscriptions.PersistentSubscriptionsClient client, ParkedMessagesRequest request, CancellationToken cancellationToken)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await client.ReplayParkedAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Replayed;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes a call about a persistent subscription on this client's server and, when that server answers that
    /// another instance runs the persistent subscription and says where, once more on that instance.
    /// </summary>
    private async Task<T> CallWithOwnerRedirectAsync<T>(Func<PersistentSubscriptions.PersistentSubscriptionsClient, Task<T>> call)
    {
        try
        {
            return await call(_persistent).ConfigureAwait(false);
        }
        catch (PersistentSubscriptionOwnedElsewhereException elsewhere) when (elsewhere.Address is { } address)
        {
            return await call(GetOwnerClient(address)).ConfigureAwait(false);
        }
    }

    /// <summary>The persistent-subscriptions client for the instance at an address, opened once and kept.</summary>
    private PersistentSubscriptions.PersistentSubscriptionsClient GetOwnerClient(Uri address) =>
        _owners.GetOrAdd(address, target => new PersistentSubscriptions.PersistentSubscriptionsClient(_redirects(target)));

    private CallInvoker OpenOwnedChannel(Uri address)
    {
        var channel = _settings is null ? GrpcChannel.ForAddress(address) : ClientChannels.OpenTo(_settings, address);
        _ownedChannels.Add(channel);
        return CreateInvoker(channel);
    }

    /// <summary>
    /// The channel as calls are made on it: with the credentials from the connection string sent
    /// on every call, and the default deadline on every unary and client-streaming call, when
    /// the settings have them.
    /// </summary>
    private CallInvoker CreateInvoker(GrpcChannel channel)
    {
        var invoker = channel.CreateCallInvoker();
        if (_settings?.DefaultDeadline is { } deadline)
        {
            invoker = invoker.Intercept(new DefaultDeadlineInterceptor(deadline, TimeProvider.System));
        }

        if (_settings is { UserName: { Length: > 0 } } || _settings?.Tenant is not null)
        {
            var credentials = _settings.UserName is { Length: > 0 } userName ? new UserCredentials(userName, _settings.Password ?? string.Empty) : null;
            invoker = invoker.Intercept(new CredentialsInterceptor(credentials, _settings.Tenant));
        }

        return invoker;
    }
}
