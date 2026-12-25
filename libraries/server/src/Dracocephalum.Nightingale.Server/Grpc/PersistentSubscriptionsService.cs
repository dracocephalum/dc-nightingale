using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Subscriptions;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The <c>PersistentSubscriptions</c> service over the subscription repository and the stream store. Create,
/// update, delete, list and replay go straight to the subscription repository; a subscription's info does too, with what
/// the running subscription adds when it runs here. A read takes the subscription's lease for this
/// instance, refuses a second consumer, runs the subscription in memory for as long as the consumer
/// stays, and turns the consumer's acknowledgements into the subscription's checkpoint.
/// </summary>
/// <param name="stores">The backend's stores and tails, one per tenant: a call resolves the subscription repository and the stream store of the tenant it was authorized for, and a running subscription those of its own tenant, and the tail its stream is numbered against.</param>
/// <param name="registry">The subscriptions live in this instance.</param>
/// <param name="routers">The routers a subscription on a plain stream takes its live events through, one per tenant.</param>
/// <param name="address">Where this instance is reached, written with every lease it takes.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class PersistentSubscriptionsService(CallContext call, ITenantStores stores, PersistentSubscriptionRegistry registry, StreamRouters routers, InstanceAddress address, TimeProvider timeProvider) : PersistentSubscriptions.PersistentSubscriptionsBase
{
    /// <summary>How long a lease lasts; it is renewed at a third of this.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);

    /// <summary>The most ids one acknowledgement may carry.</summary>
    public const int MaxIdsPerAck = 2000;

    /// <summary>How many parked or outbox messages a listing returns when the caller names no limit.</summary>
    public const int DefaultPageSize = 100;

    /// <summary>The most parked or outbox messages one listing returns.</summary>
    public const int MaxPageSize = 1000;

    /// <inheritdoc/>
    public override async Task<CreateResponse> Create(CreateRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var described = StreamRequests.DescribeStream(request.Stream, StreamOperation.PersistentSubscription);
        var stream = described.Name;
        var name = RequirePersistentSubscriptionName(request.Name);
        PersistentSubscriptionSettings settings;
        try
        {
            settings = request.Settings is null ? PersistentSubscriptionSettings.Default : request.Settings.ToPersistentSubscriptionSettings();
            settings.Validate();
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw NightingaleErrors.InvalidArgument($"Persistent subscription settings: {exception.ParamName} is out of range.");
        }
        catch (ArgumentException exception)
        {
            throw NightingaleErrors.InvalidArgument(exception.Message);
        }

        // The filter and the kind of position the subscription's numbers are in are the subscription's for life,
        // so each is checked once, here, the way a read checks it, and the kind is kept with the
        // start: the stream's own where none was stated.
        if (settings.Filter is not null)
        {
            described.RequireSupport(StreamOperation.Filter);
        }

        var kind = described.ResolveKind(settings.Start.Kind);
        if (kind == StreamPositionKind.Ordinal && !stores.GetStreams(TenantScope.Default).OrdinalsEnabled)
        {
            throw NightingaleErrors.OrdinalsNotEnabled(stream);
        }

        settings = settings with { Start = settings.Start.ToKind(kind) };

        try
        {
            await subscriptions.CreateAsync(new PersistentSubscriptionDefinition(stream, name, settings, -1), context.CancellationToken).ConfigureAwait(false);
        }
        catch (PersistentSubscriptionExistsException)
        {
            throw NightingaleErrors.PersistentSubscriptionExists(stream, name);
        }
        catch (ValueTooLongException tooLong)
        {
            throw NightingaleErrors.InvalidArgument(tooLong.Message);
        }

        return new CreateResponse();
    }

    /// <inheritdoc/>
    public override async Task<UpdateResponse> Update(UpdateRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var definition = await GetDefinitionAsync(subscriptions, request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);

        // A running subscription has its settings in memory and a consumer delivered to under them, so
        // the change is made where it runs: refused with the owner's address, and the client
        // repeats it there, where the consumer's call can be ended.
        var holder = await subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), context.CancellationToken).ConfigureAwait(false);
        if (holder is not null && !string.Equals(holder.Owner, registry.InstanceId, StringComparison.Ordinal))
        {
            throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(definition.Stream, definition.Name, holder);
        }

        // Where a subscription starts and how it counts say what its checkpoint means; they are not
        // changed under one. A field the caller left unset keeps its value.
        var current = definition.Settings;
        var asked = request.Settings ?? new Protocols.Grpc.V1.PersistentSubscriptionSettings();
        var start = asked.StartCase switch
        {
            Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromStart => StreamPosition.Start,
            Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromEnd => StreamPosition.End,
            Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromPosition => StreamPosition.From(asked.FromPosition),
            _ => current.Start,
        };
        if (!start.Matches(current.Start))
        {
            throw NightingaleErrors.InvalidArgument("Where a persistent subscription starts is fixed when it is created; delete the persistent subscription and create it again to start elsewhere.");
        }

        if (asked.StreamPositionKind.ToStreamPositionKind() is var askedKind and not StreamPositionKind.Any && askedKind != current.Start.Kind)
        {
            throw NightingaleErrors.InvalidArgument("A persistent subscription's numbering is fixed when it is created; a consumer that wants the other numbering creates another persistent subscription.");
        }

        if (asked.Filter is not null)
        {
            throw NightingaleErrors.InvalidArgument("A persistent subscription's filter is fixed when it is created, since its checkpoint means what the filter kept; a consumer that wants another filter creates another persistent subscription.");
        }

        var settings = current with
        {
            MessageTimeout = asked.MessageTimeout?.ToTimeSpan() ?? current.MessageTimeout,
            MaxRetryCount = asked.HasMaxRetryCount ? asked.MaxRetryCount : current.MaxRetryCount,
            CheckpointUpperBound = asked.CheckpointUpperBound > 0 ? asked.CheckpointUpperBound : current.CheckpointUpperBound,
            CheckpointAfter = asked.CheckpointAfter?.ToTimeSpan() ?? current.CheckpointAfter,
            CheckpointLowerBound = asked.CheckpointLowerBound > 0 ? asked.CheckpointLowerBound : current.CheckpointLowerBound,
            BufferSize = asked.BufferSize > 0 ? asked.BufferSize : current.BufferSize,
            MaxSubscriberCount = asked.HasMaxSubscriberCount ? asked.MaxSubscriberCount : current.MaxSubscriberCount,
            ConsumerStrategy = asked.ConsumerStrategy == Protocols.Grpc.V1.ConsumerStrategy.Unspecified ? current.ConsumerStrategy : asked.ConsumerStrategy.ToConsumerStrategy(),
        };
        try
        {
            settings.Validate();
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw NightingaleErrors.InvalidArgument($"Persistent subscription settings: {exception.ParamName} is out of range.");
        }

        if (!await subscriptions.UpdateSettingsAsync(definition.Id, settings, context.CancellationToken).ConfigureAwait(false))
        {
            throw NightingaleErrors.PersistentSubscriptionNotFound(definition.Stream, definition.Name);
        }

        // The consumers connected here were delivered to under the old settings; their calls
        // end and they connect again under the new ones.
        registry.Stop(definition.Id, NightingaleErrors.PersistentSubscriptionUpdated(definition.Stream, definition.Name));
        return new UpdateResponse { Settings = settings.ToWire() };
    }

    /// <inheritdoc/>
    public override async Task<DeletePersistentSubscriptionResponse> Delete(DeletePersistentSubscriptionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.PersistentSubscription).Name;
        var name = RequirePersistentSubscriptionName(request.Name);
        if (!await subscriptions.DeleteAsync(stream, name, context.CancellationToken).ConfigureAwait(false))
        {
            throw NightingaleErrors.PersistentSubscriptionNotFound(stream, name);
        }

        return new DeletePersistentSubscriptionResponse();
    }

    /// <inheritdoc/>
    public override async Task<GetInfoResponse> GetInfo(GetInfoRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var stream = StreamRequests.DescribeStream(request.Stream, StreamOperation.PersistentSubscription).Name;
        var name = RequirePersistentSubscriptionName(request.Name);
        var summary = await subscriptions.DescribeAsync(stream, name, context.CancellationToken).ConfigureAwait(false)
            ?? throw NightingaleErrors.PersistentSubscriptionNotFound(stream, name);
        var definition = summary.Definition;

        // What a running subscription has outstanding is known only where it runs, so the question goes
        // there: refused with the owner's address, and the client repeats it there. An owner that
        // advertises no address cannot be gone to, and a subscription nobody runs has nothing more to
        // say, so both are answered here with what the store holds.
        var here = summary.Holder is { } holder && string.Equals(holder.Owner, registry.InstanceId, StringComparison.Ordinal);
        if (!here && summary.Holder is { Address: not null } elsewhere)
        {
            throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(definition.Stream, definition.Name, elsewhere);
        }

        var info = summary.ToInfo();
        if (await LastKnownAsync(definition, context.CancellationToken).ConfigureAwait(false) is { } last)
        {
            info.LastKnownPosition = last;
        }

        // Asked where the subscription runs, it says how it stands now; asked elsewhere with nowhere to
        // send the client, what it last wrote to its row is the answer, already in the info.
        if (here && registry.Describe(definition.Id) is { } live)
        {
            info.Live = live.ToLiveInfo(fromOwner: true);
        }

        return new GetInfoResponse { Info = info };
    }

    /// <inheritdoc/>
    public override async Task<ListResponse> List(ListRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var stream = request.Stream.Length == 0 ? null : StreamRequests.DescribeStream(request.Stream, StreamOperation.PersistentSubscription).Name;
        var response = new ListResponse();
        foreach (var summary in await subscriptions.ListAsync(stream, context.CancellationToken).ConfigureAwait(false))
        {
            // A subscription this instance runs is asked directly, which costs nothing and is as of
            // now; the others are as their rows have them.
            var info = summary.ToInfo();
            if (summary.Holder is { } holder
                && string.Equals(holder.Owner, registry.InstanceId, StringComparison.Ordinal)
                && registry.Describe(summary.Definition.Id) is { } live)
            {
                info.Live = live.ToLiveInfo(fromOwner: true);
            }

            response.PersistentSubscriptions.Add(info);
        }

        return response;
    }

    /// <inheritdoc/>
    public override async Task<ReplayParkedResponse> ReplayParked(ParkedMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var definition = await GetDefinitionAsync(subscriptions, request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
        var stream = definition.Stream;
        var name = definition.Name;

        // A running subscription's consumer is woken by the instance that runs it, so a replay goes
        // there: refused with the owner's address, and the client repeats it there. With no
        // consumer anywhere, the move is done here and delivered at the next connection.
        var holder = await subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), context.CancellationToken).ConfigureAwait(false);
        if (holder is not null && !string.Equals(holder.Owner, registry.InstanceId, StringComparison.Ordinal))
        {
            throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(stream, name, holder);
        }

        var by = RequireKind(definition, request.StreamPositionKind);
        long? position = request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Position ? request.Position : null;
        var replayed = request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Before
            ? await subscriptions.ReplayBeforeAsync(definition.Id, request.Before, by, timeProvider.GetUtcNow(), context.CancellationToken).ConfigureAwait(false)
            : await subscriptions.ReplayAsync(definition.Id, position, by, timeProvider.GetUtcNow(), context.CancellationToken).ConfigureAwait(false);
        if (position is { } wanted && replayed == 0)
        {
            throw NightingaleErrors.ParkedMessageNotFound(stream, name, wanted);
        }

        // A consumer connected here gets the outbox at once; one connected elsewhere, or none,
        // gets it at its next connection.
        registry.Wake(definition.Id);
        return new ReplayParkedResponse { Replayed = replayed };
    }

    /// <inheritdoc/>
    public override async Task<ListParkedResponse> ListParked(ListMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var definition = await GetDefinitionAsync(subscriptions, request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
        var by = RequireKind(definition, request.StreamPositionKind);
        var response = new ListParkedResponse { StreamPositionKind = by.ToWire() };
        foreach (var message in await subscriptions.ListParkedAsync(definition.Id, by, request.HasAfter ? request.After : null, ClampLimit(request.Limit), context.CancellationToken).ConfigureAwait(false))
        {
            response.Messages.Add(new ParkedMessage
            {
                Position = by.PickNumber(message.Position, message.Revision, message.Ordinal),
                EventId = message.EventId.ToString("D"),
                Reason = message.Reason,
                RetryCount = message.Attempts,
                ParkedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.ParkedAt),
                Sequence = message.Position,
                Revision = message.Revision,
            });
        }

        return response;
    }

    /// <inheritdoc/>
    public override async Task<ListOutboxResponse> ListOutbox(ListMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        var definition = await GetDefinitionAsync(subscriptions, request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
        var by = RequireKind(definition, request.StreamPositionKind);
        var response = new ListOutboxResponse { StreamPositionKind = by.ToWire() };
        foreach (var message in await subscriptions.ListOutboxAsync(definition.Id, by, request.HasAfter ? request.After : null, ClampLimit(request.Limit), context.CancellationToken).ConfigureAwait(false))
        {
            response.Messages.Add(new OutboxMessage
            {
                Position = by.PickNumber(message.Position, message.Revision, message.Ordinal),
                EventId = message.EventId.ToString("D"),
                Reason = message.Reason,
                RetryCount = message.Attempts,
                DueAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.DueAt),
                Sequence = message.Position,
                Revision = message.Revision,
            });
        }

        return response;
    }

    /// <inheritdoc/>
    public override async Task<SkipParkedResponse> SkipParked(ParkedMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.ManageStreams, context.CancellationToken).ConfigureAwait(false);

        // Parked messages are rows and no running subscription holds them in memory, so any instance
        // removes them; there is no consumer to wake and nowhere to send the caller.
        var definition = await GetDefinitionAsync(subscriptions, request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
        long? position = request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Position ? request.Position : null;
        long? before = request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Before ? request.Before : null;
        var skipped = await subscriptions.SkipAsync(definition.Id, position, before, RequireKind(definition, request.StreamPositionKind), context.CancellationToken).ConfigureAwait(false);
        if (position is { } wanted && skipped == 0)
        {
            throw NightingaleErrors.ParkedMessageNotFound(definition.Stream, definition.Name, wanted);
        }

        return new SkipParkedResponse { Skipped = skipped };
    }

    /// <inheritdoc/>
    public override async Task Read(IAsyncStreamReader<PersistentReadRequest> requestStream, IServerStreamWriter<PersistentReadResponse> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        var subscriptions = await AuthorizePersistentSubscriptionsAsync(Permission.WriteEvents, context.CancellationToken).ConfigureAwait(false);

        var cancellationToken = context.CancellationToken;
        if (!await requestStream.MoveNext(cancellationToken).ConfigureAwait(false)
            || requestStream.Current.ContentCase != PersistentReadRequest.ContentOneofCase.Options)
        {
            throw NightingaleErrors.InvalidArgument("The first message of a persistent read carries the options.");
        }

        var options = requestStream.Current.Options;
        var stream = StreamRequests.DescribeStream(options.Stream, StreamOperation.PersistentSubscription).Name;
        var name = RequirePersistentSubscriptionName(options.Name);
        var buffer = options.BufferSize > 0 ? options.BufferSize : 10;
        var definition = await subscriptions.GetAsync(stream, name, cancellationToken).ConfigureAwait(false)
            ?? throw NightingaleErrors.PersistentSubscriptionNotFound(stream, name);

        // Which names are the same subscription is the store's to say, under whatever collation it has:
        // a case-insensitive database answers "Billing" with the subscription created as "billing". From
        // here on the subscription is its id, which the registry, the lease, the parked rows and the
        // outbox go by, and its names are the ones in its own row.
        stream = definition.Stream;
        name = definition.Name;

        // A subscription numbered by ordinal delivers nothing while its sequence is not numbered: refused
        // with the reason, as a subscription by ordinal is. One that stops later ends its
        // consumers with the reason through the subscription's own failure.
        if (definition.GetPositionKind() == StreamPositionKind.Ordinal && GetTail(definition).NumberingStopped is { } stopped && NightingaleErrors.TryTranslate(stopped, out var refused))
        {
            throw refused;
        }

        // The subscription runs once in this instance, shared by its consumers here: the first to
        // arrive starts it, the others join it, the last to leave stops it.
        var seat = await registry.JoinAsync(definition.Id, definition.Settings.MaxSubscriberCount, cancellationToken).ConfigureAwait(false)
            ?? throw NightingaleErrors.ConsumerLimitReached(stream, name, definition.Settings.MaxSubscriberCount);
        try
        {
            PersistentSubscriptionHost host;
            if (seat.First)
            {
                try
                {
                    host = await StartAsync(definition, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception cause)
                {
                    seat.Failed(cause);
                    throw;
                }

                seat.Started(host);
            }
            else
            {
                host = await seat.Host.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            await ServeAsync(host.Runtime, buffer, context.Peer, requestStream, responseStream, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (registry.Leave(seat))
            {
                try
                {
                    if (seat.Host.IsCompletedSuccessfully)
                    {
                        await StopAsync(seat.Host.Result).ConfigureAwait(false);
                    }
                }
                finally
                {
                    registry.Closed(seat);
                }
            }
        }
    }

    /// <summary>Starts a subscription in this instance, under its lease.</summary>
    private async Task<PersistentSubscriptionHost> StartAsync(PersistentSubscriptionDefinition definition, CancellationToken cancellationToken)
    {
        // Refused with the owner's address: the client goes there itself, the way the reference
        // client follows a not-leader answer.
        var lease = PersistentSubscriptionDefinition.GetLeaseName(definition.Id);
        var owner = await GetPersistentSubscriptions(definition).AcquireLeaseAsync(lease, registry.InstanceId, address.Current, LeaseDuration, cancellationToken).ConfigureAwait(false);
        if (owner is not null)
        {
            throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(definition.Stream, definition.Name, owner);
        }

        var runtime = new PersistentSubscriptionRuntime(GetStreams(definition), GetTail(definition), routers.For(TenantScope.OfStoreTenant(definition.TenantId)), GetPersistentSubscriptions(definition), registry.InstanceId, timeProvider, definition);
        return new PersistentSubscriptionHost(definition, runtime, (live, token) => KeepAsync(live, definition, lease, token));
    }

    /// <summary>Stops a subscription in this instance: its last consumer has left.</summary>
    private async Task StopAsync(PersistentSubscriptionHost host)
    {
        try
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            // Cleared before the lease goes, so the row never says a consumer is connected under
            // no lease; an instance that dies first leaves it, and readers go by the lease.
            var subscriptions = GetPersistentSubscriptions(host.Definition);
            _ = await subscriptions.SaveLiveAsync(host.Definition.Id, null, registry.InstanceId, CancellationToken.None).ConfigureAwait(false);
            await subscriptions.ReleaseLeaseAsync(PersistentSubscriptionDefinition.GetLeaseName(host.Definition.Id), registry.InstanceId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The size of a page of messages: the default where none is asked, and never above the most.</summary>
    private static int ClampLimit(int asked) => asked switch
    {
        <= 0 => DefaultPageSize,
        > MaxPageSize => throw NightingaleErrors.InvalidArgument($"A page holds at most {MaxPageSize} messages."),
        _ => asked,
    };

    /// <summary>
    /// The subscription two names find, known from here on by the names in its own row. Which names are
    /// the same subscription is the store's to say, under whatever collation it has: a case-insensitive
    /// database answers "Billing" with the subscription created as "billing".
    /// </summary>
    private static async Task<PersistentSubscriptionDefinition> GetDefinitionAsync(IPersistentSubscriptionRepository subscriptions, string streamName, string subscriptionName, CancellationToken cancellationToken)
    {
        var stream = StreamRequests.DescribeStream(streamName, StreamOperation.PersistentSubscription).Name;
        var name = RequirePersistentSubscriptionName(subscriptionName);
        return await subscriptions.GetAsync(stream, name, cancellationToken).ConfigureAwait(false)
            ?? throw NightingaleErrors.PersistentSubscriptionNotFound(stream, name);
    }

    /// <summary>
    /// The last number of the subscription's stream, in the subscription's numbering: an ordinal under ordinal
    /// numbering, a position for <c>$all</c> or a virtual stream, a revision for a plain stream.
    /// </summary>
    private async Task<long?> LastKnownAsync(PersistentSubscriptionDefinition definition, CancellationToken cancellationToken)
    {
        var store = GetStreams(definition);
        var tail = GetTail(definition);
        var stream = StreamDescriptor.Parse(definition.Stream);
        if (stream.Shape == StreamShape.Virtual)
        {
            var head = definition.GetPositionKind() == StreamPositionKind.Ordinal
                ? await store.GetOrdinalRangeAsync(stream.Virtual, cancellationToken).ConfigureAwait(false)
                : await store.GetVirtualStreamRangeAsync(stream.Virtual, tail.Head, cancellationToken).ConfigureAwait(false);
            return head?.Last.Value;
        }

        if (stream.Shape == StreamShape.All)
        {
            return tail.Head > 0 ? tail.Head : null;
        }

        try
        {
            return (await store.ReadAsync(definition.Stream, Direction.Backwards, null, 1, cancellationToken).ConfigureAwait(false))?.StreamRange.Last.Value;
        }
        catch (StreamDeletedException)
        {
            // A subscription outlives its stream; a deleted stream has no last number to report.
            return null;
        }
    }

    private static string RequirePersistentSubscriptionName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 250)
        {
            throw NightingaleErrors.InvalidArgument("A persistent subscription name is 1 to 250 characters.");
        }

        return name;
    }

    private static List<Guid> ParseIds(IEnumerable<string> ids)
    {
        var parsed = new List<Guid>();
        foreach (var id in ids)
        {
            if (!Guid.TryParseExact(id, "D", out var guid))
            {
                throw NightingaleErrors.InvalidArgument("An event id is a UUID in its canonical form.");
            }

            parsed.Add(guid);
        }

        if (parsed.Count > MaxIdsPerAck)
        {
            throw NightingaleErrors.InvalidArgument($"At most {MaxIdsPerAck} ids per acknowledgement.");
        }

        return parsed;
    }

    /// <summary>
    /// Serves one consumer of a running subscription: its events go out as the subscription hands them over,
    /// what it acknowledges or refuses goes back, and the call ends when the consumer completes
    /// its requests, a clean leave, when it goes away, or when the subscription has no more for it,
    /// with the cause.
    /// </summary>
    private async Task ServeAsync(PersistentSubscriptionRuntime live, int buffer, string? peer, IAsyncStreamReader<PersistentReadRequest> requestStream, IServerStreamWriter<PersistentReadResponse> responseStream, CancellationToken cancellationToken)
    {
        var consumer = live.Join(buffer, peer);
        try
        {
            // Written now, so a listing shows the consumer as soon as it is connected, and again
            // with every renewal of the lease. Refused, the lease is no longer this instance's,
            // and the keeper's next renewal ends the call with who owns the subscription; the
            // confirmation goes out all the same, and the end follows.
            _ = await GetPersistentSubscriptions(live.Definition).SaveLiveAsync(live.Definition.Id, live.Describe(), registry.InstanceId, cancellationToken).ConfigureAwait(false);
            await responseStream.WriteAsync(
                new PersistentReadResponse { Confirmed = ConfirmedAt(consumer.Id, live.Checkpoint, live.Definition.GetPositionKind()) },
                cancellationToken).ConfigureAwait(false);

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = ending.Token;
            var sending = SendAsync(consumer, responseStream, token);
            var receiving = ReceiveAsync(live, requestStream, token);

            var first = await Task.WhenAny(sending, receiving).ConfigureAwait(false);
            await ending.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(sending, receiving).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ending the call cancels the other; the first task's outcome is what matters.
            }

            await first.ConfigureAwait(false);
        }
        finally
        {
            live.Leave(consumer);
        }
    }

    private static async Task SendAsync(SubscriptionConsumer consumer, IServerStreamWriter<PersistentReadResponse> responseStream, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in consumer.Outgoing.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await responseStream.WriteAsync(
                    new PersistentReadResponse { Event = new PersistentEvent { Event = message.Record.ToRecordedEvent(), RetryCount = message.RetryCount } },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception thrown) when (thrown is not RpcException
            && consumer.Outgoing.Reader.Completion is { IsFaulted: true, Exception.InnerException: { } cause }
            && NightingaleErrors.TryTranslate(cause, out var status))
        {
            // The subscription completed the channel with a cause, which reading the channel throws as
            // it is; where the cause is a refusal, the call ends with the status the contract
            // promises for it. Only what the subscription ended with is translated, never a failure of
            // the sending itself.
            throw status;
        }
    }

    private static async Task ReceiveAsync(PersistentSubscriptionRuntime live, IAsyncStreamReader<PersistentReadRequest> requestStream, CancellationToken cancellationToken)
    {
        while (await requestStream.MoveNext(cancellationToken).ConfigureAwait(false))
        {
            switch (requestStream.Current.ContentCase)
            {
                case PersistentReadRequest.ContentOneofCase.Ack:
                    await live.AcknowledgeAsync(ParseIds(requestStream.Current.Ack.Ids)).ConfigureAwait(false);
                    break;
                case PersistentReadRequest.ContentOneofCase.Nack:
                    var nack = requestStream.Current.Nack;
                    await live.RefuseAsync(ParseIds(nack.Ids), nack.Action.ToNackAction(), nack.Reason).ConfigureAwait(false);
                    break;
                default:
                    throw NightingaleErrors.InvalidArgument("After the options, every message of a persistent read acknowledges or refuses events.");
            }
        }
    }

    /// <summary>Renews the lease, redelivers what timed out and writes how the subscription stands, on a cadence tied to the message timeout.</summary>
    private async Task KeepAsync(PersistentSubscriptionRuntime live, PersistentSubscriptionDefinition definition, string lease, CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromTicks(Math.Min(definition.Settings.MessageTimeout.Ticks / 2, LeaseDuration.Ticks / 3));
        while (true)
        {
            await Task.Delay(interval, timeProvider, cancellationToken).ConfigureAwait(false);
            var owner = await GetPersistentSubscriptions(definition).AcquireLeaseAsync(lease, registry.InstanceId, address.Current, LeaseDuration, cancellationToken).ConfigureAwait(false);
            if (owner is not null)
            {
                throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(definition.Stream, definition.Name, owner);
            }

            await live.ExpireAsync().ConfigureAwait(false);
            if (!await GetPersistentSubscriptions(definition).SaveLiveAsync(definition.Id, live.Describe(), registry.InstanceId, cancellationToken).ConfigureAwait(false))
            {
                // Refused between two renewals: the lease changed hands under the write.
                var holder = await GetPersistentSubscriptions(definition).LeaseHolderAsync(lease, cancellationToken).ConfigureAwait(false);
                throw NightingaleErrors.PersistentSubscriptionOwnedElsewhere(definition.Stream, definition.Name, holder);
            }
        }
    }

    /// <summary>Authorizes the call, to manage a subscription or to consume one, and returns its tenant's subscription repository.</summary>
    private async Task<IPersistentSubscriptionRepository> AuthorizePersistentSubscriptionsAsync(Permission permission, CancellationToken cancellationToken) =>
        stores.GetPersistentSubscriptions(await call.AuthorizeOrRefuseAsync(permission, cancellationToken).ConfigureAwait(false));

    /// <summary>The stream store of a subscription's own tenant, for its runtime; the call that started it may be another tenant's admin.</summary>
    private IStreamStore GetStreams(PersistentSubscriptionDefinition definition) => stores.GetStreams(TenantScope.OfStoreTenant(definition.TenantId));

    /// <summary>The subscription repository of a subscription's own tenant.</summary>
    private IPersistentSubscriptionRepository GetPersistentSubscriptions(PersistentSubscriptionDefinition definition) => stores.GetPersistentSubscriptions(TenantScope.OfStoreTenant(definition.TenantId));

    /// <summary>The tail of a subscription's own tenant: the head its stream is numbered against.</summary>
    private IStoreTail GetTail(PersistentSubscriptionDefinition definition) => stores.GetTail(TenantScope.OfStoreTenant(definition.TenantId));

    // The subscription's kind of position, which a caller's stated kind has to be: none stated is the
    // subscription's, and another is refused, so that a number of one kind is never read as another.
    private static StreamPositionKind RequireKind(PersistentSubscriptionDefinition definition, Protocols.Grpc.V1.StreamPositionKind stated)
    {
        var kind = definition.GetPositionKind();
        var asked = stated.ToStreamPositionKind();
        return asked == StreamPositionKind.Any || asked == kind
            ? kind
            : throw NightingaleErrors.InvalidArgument($"The persistent subscription '{definition.Name}' on '{definition.Stream}' counts in positions of the kind {kind}, not {asked}.");
    }

    // A subscription with no checkpoint yet, which the runtime counts as -1, leaves the field unset.
    private static PersistentSubscriptionConfirmed ConfirmedAt(Guid consumerId, long checkpoint, StreamPositionKind kind)
    {
        var confirmed = new PersistentSubscriptionConfirmed { SubscriptionId = consumerId.ToString("D"), StreamPositionKind = kind.ToWire() };
        if (checkpoint >= 0)
        {
            confirmed.Checkpoint = checkpoint;
        }

        return confirmed;
    }
}
