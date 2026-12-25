using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Subscriptions;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The gRPC face of persistent subscriptions. The calls that manage one read their request off
/// the wire, hand it to the <see cref="PersistentSubscriptionManager"/>, and write the answer, or
/// the refusal as the status the contract promises, back. A read takes the subscription's lease
/// for this instance, runs the subscription in memory for as long as a consumer stays, and turns
/// the consumer's acknowledgements into the subscription's checkpoint.
/// </summary>
/// <param name="call">The call's context, which a read authorizes through.</param>
/// <param name="manager">The persistent subscriptions, for any transport.</param>
/// <param name="stores">The backend's stores and tails, one per tenant: a call resolves the subscription repository and the stream store of the tenant it was authorized for, and a running subscription those of its own tenant, and the tail its stream is numbered against.</param>
/// <param name="registry">The subscriptions live in this instance.</param>
/// <param name="routers">The routers a subscription on a plain stream takes its live events through, one per tenant.</param>
/// <param name="address">Where this instance is reached, written with every lease it takes.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class PersistentSubscriptionsService(CallContext call, PersistentSubscriptionManager manager, ITenantStores stores, PersistentSubscriptionRegistry registry, StreamRouters routers, InstanceAddress address, TimeProvider timeProvider) : PersistentSubscriptions.PersistentSubscriptionsBase
{
    /// <summary>How long a lease lasts; it is renewed at a third of this.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);

    /// <summary>The most ids one acknowledgement may carry.</summary>
    public const int MaxIdsPerAck = 2000;

    /// <inheritdoc/>
    public override Task<CreateResponse> Create(CreateRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var settings = request.Settings is null ? PersistentSubscriptionSettings.Default : request.Settings.ToPersistentSubscriptionSettings();
            await manager.CreateAsync(request.Stream, request.Name, settings, context.CancellationToken).ConfigureAwait(false);
            return new CreateResponse();
        });
    }

    /// <inheritdoc/>
    public override Task<UpdateResponse> Update(UpdateRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            // A field the caller left unset keeps its value.
            var asked = request.Settings ?? new Protocols.Grpc.V1.PersistentSubscriptionSettings();
            var change = new PersistentSubscriptionSettingsChange
            {
                Start = asked.StartCase switch
                {
                    Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromStart => StreamPosition.Start,
                    Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromEnd => StreamPosition.End,
                    Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromPosition => StreamPosition.From(asked.FromPosition),
                    _ => null,
                },
                PositionKind = asked.StreamPositionKind.ToStreamPositionKind(),
                HasFilter = asked.Filter is not null,
                MessageTimeout = asked.MessageTimeout?.ToTimeSpan(),
                MaxRetryCount = asked.HasMaxRetryCount ? asked.MaxRetryCount : null,
                CheckpointUpperBound = asked.CheckpointUpperBound > 0 ? asked.CheckpointUpperBound : null,
                CheckpointAfter = asked.CheckpointAfter?.ToTimeSpan(),
                CheckpointLowerBound = asked.CheckpointLowerBound > 0 ? asked.CheckpointLowerBound : null,
                BufferSize = asked.BufferSize > 0 ? asked.BufferSize : null,
                MaxSubscriberCount = asked.HasMaxSubscriberCount ? asked.MaxSubscriberCount : null,
                ConsumerStrategy = asked.ConsumerStrategy == Protocols.Grpc.V1.ConsumerStrategy.Unspecified ? null : asked.ConsumerStrategy.ToConsumerStrategy(),
            };
            var settings = await manager.UpdateAsync(request.Stream, request.Name, change, context.CancellationToken).ConfigureAwait(false);
            return new UpdateResponse { Settings = settings.ToWire() };
        });
    }

    /// <inheritdoc/>
    public override Task<DeletePersistentSubscriptionResponse> Delete(DeletePersistentSubscriptionRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            await manager.DeleteAsync(request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
            return new DeletePersistentSubscriptionResponse();
        });
    }

    /// <inheritdoc/>
    public override Task<GetInfoResponse> GetInfo(GetInfoRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () => new GetInfoResponse
        {
            Info = (await manager.DescribeAsync(request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false)).ToInfo(),
        });
    }

    /// <inheritdoc/>
    public override Task<ListResponse> List(ListRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var response = new ListResponse();
            var stream = request.Stream.Length == 0 ? null : request.Stream;
            response.PersistentSubscriptions.AddRange((await manager.ListAsync(stream, context.CancellationToken).ConfigureAwait(false)).Select(described => described.ToInfo()));
            return response;
        });
    }

    /// <inheritdoc/>
    public override Task<ReplayParkedResponse> ReplayParked(ParkedMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () => new ReplayParkedResponse
        {
            Replayed = await manager.ReplayParkedAsync(request.Stream, request.Name, GetPosition(request), GetBefore(request), request.StreamPositionKind.ToStreamPositionKind(), context.CancellationToken).ConfigureAwait(false),
        });
    }

    /// <inheritdoc/>
    public override Task<ListParkedResponse> ListParked(ListMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var page = await manager.ListParkedAsync(request.Stream, request.Name, request.StreamPositionKind.ToStreamPositionKind(), request.HasAfter ? request.After : null, request.Limit, context.CancellationToken).ConfigureAwait(false);
            var response = new ListParkedResponse { StreamPositionKind = page.PositionKind.ToWire() };
            foreach (var message in page.Messages)
            {
                response.Messages.Add(new ParkedMessage
                {
                    Position = page.PositionKind.PickNumber(message.Position, message.Revision, message.Ordinal),
                    EventId = message.EventId.ToString("D"),
                    Reason = message.Reason,
                    RetryCount = message.Attempts,
                    ParkedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.ParkedAt),
                    Sequence = message.Position,
                    Revision = message.Revision,
                });
            }

            return response;
        });
    }

    /// <inheritdoc/>
    public override Task<ListOutboxResponse> ListOutbox(ListMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var page = await manager.ListOutboxAsync(request.Stream, request.Name, request.StreamPositionKind.ToStreamPositionKind(), request.HasAfter ? request.After : null, request.Limit, context.CancellationToken).ConfigureAwait(false);
            var response = new ListOutboxResponse { StreamPositionKind = page.PositionKind.ToWire() };
            foreach (var message in page.Messages)
            {
                response.Messages.Add(new OutboxMessage
                {
                    Position = page.PositionKind.PickNumber(message.Position, message.Revision, message.Ordinal),
                    EventId = message.EventId.ToString("D"),
                    Reason = message.Reason,
                    RetryCount = message.Attempts,
                    DueAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.DueAt),
                    Sequence = message.Position,
                    Revision = message.Revision,
                });
            }

            return response;
        });
    }

    /// <inheritdoc/>
    public override Task<SkipParkedResponse> SkipParked(ParkedMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () => new SkipParkedResponse
        {
            Skipped = await manager.SkipParkedAsync(request.Stream, request.Name, GetPosition(request), GetBefore(request), request.StreamPositionKind.ToStreamPositionKind(), context.CancellationToken).ConfigureAwait(false),
        });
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

    private static long? GetPosition(ParkedMessagesRequest request) =>
        request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Position ? request.Position : null;

    private static long? GetBefore(ParkedMessagesRequest request) =>
        request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Before ? request.Before : null;

    /// <summary>Runs a call and turns what the manager refused into the status the contract promises.</summary>
    private static async Task<TResponse> ServeAsync<TResponse>(Func<Task<TResponse>> serve)
    {
        try
        {
            return await serve().ConfigureAwait(false);
        }
        catch (Exception exception) when (NightingaleErrors.TryTranslate(exception, out var status))
        {
            throw status;
        }
    }

    private static string RequirePersistentSubscriptionName(string name)
    {
        try
        {
            return PersistentSubscriptionManager.RequireName(name);
        }
        catch (ArgumentException exception)
        {
            throw NightingaleErrors.InvalidArgument(exception.Message);
        }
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
