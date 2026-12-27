using System.Collections.Concurrent;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;

namespace Dracocephalum.Nightingale.Client;

/// <summary>
/// The client of a Nightingale server. A stream is worked with through its own client, got from
/// <see cref="GetStream"/>: append under an expected state, read in either direction, subscribe,
/// set and read its metadata, reset, archive or delete it, and reach its persistent
/// subscriptions. What is about no one stream is here: an append to several streams, the listing
/// of persistent subscriptions, and the management calls. A failed call surfaces as a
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

    /// <summary>Gets the persistent-subscription calls on this client's own server.</summary>
    internal PersistentSubscriptions.PersistentSubscriptionsClient Persistent => _persistent;

    /// <summary>
    /// Gets the client of a stream: a plain stream, <c>$all</c> or a virtual stream, by its name.
    /// Nothing is asked of the server: the client is the name and this connection, and a name the
    /// server does not take is refused by the first call made on it.
    /// </summary>
    /// <param name="name">The stream's name.</param>
    /// <returns>The stream's client.</returns>
    /// <exception cref="ArgumentException">The name is empty.</exception>
    public StreamClient GetStream(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new StreamClient(this, _streams, name);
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
    /// Lists the persistent subscriptions, every one or those of one stream, each with
    /// what the store holds about it. A running persistent subscription's numbers are in the listing as the subscription
    /// last wrote them, a few seconds old; <see cref="PersistentSubscriptionClient.GetInfoAsync"/> gives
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

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        foreach (var channel in _ownedChannels)
        {
            channel.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Makes a call about a persistent subscription on this client's server and, when that server answers that
    /// another instance runs the persistent subscription and says where, once more on that instance.
    /// </summary>
    internal async Task<T> CallWithOwnerRedirectAsync<T>(Func<PersistentSubscriptions.PersistentSubscriptionsClient, Task<T>> call)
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
