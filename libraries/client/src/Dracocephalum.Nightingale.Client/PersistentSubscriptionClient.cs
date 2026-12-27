using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;

namespace Dracocephalum.Nightingale.Client;

/// <summary>
/// The client of one persistent subscription, got from its stream's client with
/// <see cref="StreamClient.GetPersistentSubscription"/> and then worked with: create it, change
/// it, describe it, delete it, connect a consumer to it, and see to its parked messages and its
/// outbox, none of which repeats the stream and the name. It is the two names and the connection,
/// so getting one asks the server nothing: a subscription that is not there is the server's
/// not-found on the first call made. A persistent subscription runs in one server instance at a
/// time; when another instance answers that it runs elsewhere and says where, the call is made
/// there instead, once. Thread-safe.
/// </summary>
public sealed class PersistentSubscriptionClient
{
    private readonly NightingaleClient _client;

    internal PersistentSubscriptionClient(NightingaleClient client, string stream, string name)
    {
        _client = client;
        Stream = stream;
        Name = name;
    }

    /// <summary>Gets the name of the stream the persistent subscription is over, as it was given.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name, unique per stream, as it was given.</summary>
    public string Name { get; }

    /// <summary>Creates the persistent subscription over its stream: a plain stream, <c>$all</c> or a virtual stream.</summary>
    /// <param name="settings">The settings; the defaults when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the persistent subscription exists.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A persistent subscription with that name exists on the stream.</exception>
    /// <exception cref="ArgumentException">The stream is not read in the kind of position the settings' start states.</exception>
    /// <exception cref="NotSupportedException">The stream takes no persistent subscription, no filter, or no ordinals, and the settings ask for one.</exception>
    public Task CreateAsync(PersistentSubscriptionSettings? settings = null, CancellationToken cancellationToken = default)
    {
        var resolved = settings ?? PersistentSubscriptionSettings.Default;
        return NightingaleErrorMapping.CallAsync(async () => await _client.Persistent.CreateAsync(new CreateRequest { Stream = Stream, Name = Name, Settings = resolved.ToWire() }, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Creates the persistent subscription where there is none of its name on the stream, and
    /// leaves the one that is there where its settings are these: what code that sets its
    /// subscription up each time it starts calls. The server decides in the one call. A
    /// subscription there under other settings is refused and not changed;
    /// <see cref="UpdateAsync"/> is how settings are changed. Each setting is compared exactly,
    /// but for the kind of the start: a start of no stated kind matches a subscription of any kind.
    /// </summary>
    /// <param name="settings">The settings; the defaults when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when this call created the persistent subscription; <see langword="false"/> when it was there already, under these settings.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A persistent subscription with that name exists on the stream under other settings, which <see cref="PersistentSubscriptionExistsException.DifferingSettings"/> names.</exception>
    /// <exception cref="ArgumentException">The stream is not read in the kind of position the settings' start states.</exception>
    /// <exception cref="NotSupportedException">The stream takes no persistent subscription, no filter, or no ordinals, and the settings ask for one.</exception>
    public async Task<bool> CreateIfNotExistsAsync(PersistentSubscriptionSettings? settings = null, CancellationToken cancellationToken = default)
    {
        var resolved = settings ?? PersistentSubscriptionSettings.Default;
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _client.Persistent.CreateAsync(new CreateRequest { Stream = Stream, Name = Name, Settings = resolved.ToWire(), IfNotExists = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Created;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes the persistent subscription's settings in place: its timeouts, its retry limit, its
    /// checkpoint bounds, its buffer size and its consumer limit, all taken from the settings
    /// given. Where the persistent subscription starts, and the kind of position that is, are
    /// fixed when it is created, so its start is not sent and stays as it is. A consumer
    /// connected to it is disconnected with <see cref="PersistentSubscriptionUpdatedException"/>
    /// and connects again under the new settings.
    /// </summary>
    /// <param name="settings">The settings to change to; its start is ignored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persistent subscription's settings after the change, with the start it has, of its kind.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<PersistentSubscriptionSettings> UpdateAsync(PersistentSubscriptionSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var wire = settings.ToWire();
        wire.ClearStart();
        wire.StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Any;
        var request = new UpdateRequest { Stream = Stream, Name = Name, Settings = wire };
        return await _client.CallWithOwnerRedirectAsync(owner => NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await owner.UpdateAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Settings.ToPersistentSubscriptionSettings();
        })).ConfigureAwait(false);
    }

    /// <summary>Deletes the persistent subscription, its checkpoint and its parked messages.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the persistent subscription is gone.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public Task DeleteAsync(CancellationToken cancellationToken = default) =>
        NightingaleErrorMapping.CallAsync(async () => await _client.Persistent.DeleteAsync(new DeletePersistentSubscriptionRequest { Stream = Stream, Name = Name }, cancellationToken: cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Deletes the persistent subscription where there is one, with its checkpoint and its parked
    /// messages: what code that tears its subscription down, and may run more than once, calls.
    /// The server decides in the one call.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when this call deleted the persistent subscription; <see langword="false"/> when there was none.</returns>
    public async Task<bool> DeleteIfExistsAsync(CancellationToken cancellationToken = default)
    {
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _client.Persistent.DeleteAsync(new DeletePersistentSubscriptionRequest { Stream = Stream, Name = Name, IfExists = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Deleted;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Describes the persistent subscription: its settings, its checkpoint, what is parked and on
    /// its outbox, the last number of its stream, and where it runs. While a consumer is
    /// connected, the instance that runs it answers and adds what only it knows.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persistent subscription's description.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<PersistentSubscriptionInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        var request = new GetInfoRequest { Stream = Stream, Name = Name };
        return await _client.CallWithOwnerRedirectAsync(owner => NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await owner.GetInfoAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Info.ToPersistentSubscriptionInfo();
        })).ConfigureAwait(false);
    }

    /// <summary>
    /// Connects to the persistent subscription as its consumer and waits for the server's
    /// confirmation; the connection then streams the events, each to be acknowledged or refused.
    /// </summary>
    /// <param name="bufferSize">How many delivered, unacknowledged events to hold at once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The confirmed connection.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ConsumerLimitReachedException">The persistent subscription already has its consumer.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">The persistent subscription runs in another instance that advertises no address, or the instance it named refused too.</exception>
    public async Task<PersistentSubscription> ConnectAsync(int bufferSize = 10, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        return await _client.CallWithOwnerRedirectAsync(owner => OpenAsync(owner, bufferSize, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Puts parked messages back in front of the persistent subscription, on its outbox: all of them, or the one at a position.</summary>
    /// <param name="position">The parked message's position, as its listing gives it; of the persistent subscription's kind where it states none; all of them when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were put back.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at that position.</exception>
    public Task<int> ReplayParkedAsync(StreamPosition? position = null, CancellationToken cancellationToken = default) =>
        ReplayAsync(BuildParkedRequest(position, null), cancellationToken);

    /// <summary>
    /// Moves every parked message before a position to the persistent subscription's outbox, to
    /// be delivered again ahead of the stream, as <see cref="ReplayParkedAsync"/> moves all or one.
    /// </summary>
    /// <param name="before">The position the replayed messages are before; of the persistent subscription's kind where it states none, and refused where it states another.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were put back.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public Task<int> ReplayParkedBeforeAsync(StreamPosition before, CancellationToken cancellationToken = default) =>
        ReplayAsync(BuildParkedRequest(null, before), cancellationToken);

    /// <summary>
    /// Removes parked messages for good, so the persistent subscription never delivers them: all
    /// of them, or the one at a position. The events stay in their streams.
    /// </summary>
    /// <param name="position">The position of the one message to remove, as its listing gives it; of the persistent subscription's kind where it states none; all of them when null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at that position.</exception>
    public Task<int> SkipParkedAsync(StreamPosition? position = null, CancellationToken cancellationToken = default) =>
        SkipAsync(BuildParkedRequest(position, null), cancellationToken);

    /// <summary>Removes every parked message before a position for good.</summary>
    /// <param name="before">The position the removed messages are before; of the persistent subscription's kind where it states none, and refused where it states another.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public Task<int> SkipParkedBeforeAsync(StreamPosition before, CancellationToken cancellationToken = default) =>
        SkipAsync(BuildParkedRequest(null, before), cancellationToken);

    /// <summary>
    /// Lists the persistent subscription's parked messages in the order of their positions, a
    /// page at a time: which event each is, why it was parked and at which retry count.
    /// </summary>
    /// <param name="after">Only messages after this position, the last of the page before; from the first when null.</param>
    /// <param name="limit">The most messages to return, 1000 at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page; fewer than the limit means there are no more.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<IReadOnlyList<ParkedMessageInfo>> ListParkedAsync(StreamPosition? after = null, int limit = 100, CancellationToken cancellationToken = default)
    {
        var request = BuildPageRequest(after, limit);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _client.Persistent.ListParkedAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Messages.Select(message => message.ToParkedMessageInfo(response.StreamPositionKind.ToStreamPositionKind())).ToList();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the messages on the persistent subscription's outbox the same way: parked messages a
    /// replay put back, not delivered yet.
    /// </summary>
    /// <param name="after">Only messages after this position, the last of the page before; from the first when null.</param>
    /// <param name="limit">The most messages to return, 1000 at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page; fewer than the limit means there are no more.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such persistent subscription.</exception>
    public async Task<IReadOnlyList<OutboxMessageInfo>> ListOutboxAsync(StreamPosition? after = null, int limit = 100, CancellationToken cancellationToken = default)
    {
        var request = BuildPageRequest(after, limit);
        return await NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _client.Persistent.ListOutboxAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Messages.Select(message => message.ToOutboxMessageInfo(response.StreamPositionKind.ToStreamPositionKind())).ToList();
        }).ConfigureAwait(false);
    }

    private async Task<PersistentSubscription> OpenAsync(PersistentSubscriptions.PersistentSubscriptionsClient owner, int bufferSize, CancellationToken cancellationToken)
    {
        var call = owner.Read(cancellationToken: cancellationToken);
        var subscription = new PersistentSubscription(Stream, Name, call, cancellationToken);
        _ = subscription.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = Stream, Name = Name, BufferSize = bufferSize } });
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

    // A running subscription's consumer is woken by the instance that runs it, so a replay follows the owner.
    private Task<int> ReplayAsync(ParkedMessagesRequest request, CancellationToken cancellationToken) =>
        _client.CallWithOwnerRedirectAsync(owner => NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await owner.ReplayParkedAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Replayed;
        }));

    // Asked of whichever instance answers, with no owner to follow: parked messages are rows that
    // any instance removes, so the server never refuses this call with an owner's address.
    private Task<int> SkipAsync(ParkedMessagesRequest request, CancellationToken cancellationToken) =>
        NightingaleErrorMapping.CallAsync(async () =>
        {
            var response = await _client.Persistent.SkipParkedAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Skipped;
        });

    // The parked messages a replay or a skip names: the one at a position, those before one, or all.
    private ParkedMessagesRequest BuildParkedRequest(StreamPosition? position, StreamPosition? before)
    {
        var request = new ParkedMessagesRequest { Stream = Stream, Name = Name };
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

    private ListMessagesRequest BuildPageRequest(StreamPosition? after, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var request = new ListMessagesRequest { Stream = Stream, Name = Name, Limit = limit };
        if (after is { } position)
        {
            request.After = position.Value;
            request.StreamPositionKind = position.Kind.ToWire();
        }

        return request;
    }
}
