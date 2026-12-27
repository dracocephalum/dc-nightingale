using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Subscriptions;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The gRPC face of persistent subscriptions. The calls that manage one read their request off
/// the wire, hand it to the <see cref="PersistentSubscriptionManager"/>, and write the answer, or
/// the refusal as the status the contract promises, back. A read connects its consumer through
/// the manager and carries the connection: the subscription's events out, and what the consumer
/// acknowledges or refuses back.
/// </summary>
/// <param name="manager">The persistent subscriptions, for any transport.</param>
internal sealed class PersistentSubscriptionsService(PersistentSubscriptionManager manager) : PersistentSubscriptions.PersistentSubscriptionsBase
{
    /// <inheritdoc/>
    public override Task<CreateResponse> Create(CreateRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var settings = request.Settings is null ? PersistentSubscriptionSettings.Default : request.Settings.ToPersistentSubscriptionSettings();
            if (request.IfNotExists)
            {
                return new CreateResponse { Created = await manager.CreateIfNotExistsAsync(request.Stream, request.Name, settings, context.CancellationToken).ConfigureAwait(false) };
            }

            await manager.CreateAsync(request.Stream, request.Name, settings, context.CancellationToken).ConfigureAwait(false);
            return new CreateResponse { Created = true };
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
            if (request.IfExists)
            {
                return new DeletePersistentSubscriptionResponse { Deleted = await manager.DeleteIfExistsAsync(request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false) };
            }

            await manager.DeleteAsync(request.Stream, request.Name, context.CancellationToken).ConfigureAwait(false);
            return new DeletePersistentSubscriptionResponse { Deleted = true };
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
            Replayed = await manager.ReplayParkedAsync(request.Stream, request.Name, GetPosition(request), GetBefore(request), context.CancellationToken).ConfigureAwait(false),
        });
    }

    /// <inheritdoc/>
    public override Task<ListParkedResponse> ListParked(ListMessagesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return ServeAsync(async () =>
        {
            var page = await manager.ListParkedAsync(request.Stream, request.Name, GetAfter(request), request.Limit, context.CancellationToken).ConfigureAwait(false);
            var response = new ListParkedResponse { StreamPositionKind = page.PositionKind.ToWire() };
            foreach (var message in page.Messages)
            {
                response.Messages.Add(new ParkedMessage
                {
                    Position = message.GetPosition(page.PositionKind).Value,
                    EventId = message.EventId.ToString("D"),
                    Reason = message.Reason,
                    RetryCount = message.Attempts,
                    ParkedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.ParkedAt),
                    Sequence = message.Sequence,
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
            var page = await manager.ListOutboxAsync(request.Stream, request.Name, GetAfter(request), request.Limit, context.CancellationToken).ConfigureAwait(false);
            var response = new ListOutboxResponse { StreamPositionKind = page.PositionKind.ToWire() };
            foreach (var message in page.Messages)
            {
                response.Messages.Add(new OutboxMessage
                {
                    Position = message.GetPosition(page.PositionKind).Value,
                    EventId = message.EventId.ToString("D"),
                    Reason = message.Reason,
                    RetryCount = message.Attempts,
                    DueAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(message.DueAt),
                    Sequence = message.Sequence,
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
            Skipped = await manager.SkipParkedAsync(request.Stream, request.Name, GetPosition(request), GetBefore(request), context.CancellationToken).ConfigureAwait(false),
        });
    }

    /// <inheritdoc/>
    public override async Task Read(IAsyncStreamReader<PersistentReadRequest> requestStream, IServerStreamWriter<PersistentReadResponse> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        if (!await requestStream.MoveNext(cancellationToken).ConfigureAwait(false)
            || requestStream.Current.ContentCase != PersistentReadRequest.ContentOneofCase.Options)
        {
            throw NightingaleErrors.InvalidArgument("The first message of a persistent read carries the options.");
        }

        var options = requestStream.Current.Options;
        var connection = await ServeAsync(() => manager.ConnectAsync(options.Stream, options.Name, options.BufferSize > 0 ? options.BufferSize : null, cancellationToken)).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            // The confirmation goes out even where the lease was lost as the consumer connected:
            // the end, with who owns the subscription, follows it.
            await responseStream.WriteAsync(new PersistentReadResponse { Confirmed = ToConfirmed(connection) }, cancellationToken).ConfigureAwait(false);

            // The call ends when the consumer completes its requests, a clean leave, when it goes
            // away, or when the subscription has no more for it, with the cause.
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = ending.Token;
            var sending = SendAsync(connection, responseStream, token);
            var receiving = ReceiveAsync(connection, requestStream, token);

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
    }

    private static StreamPosition? GetPosition(ParkedMessagesRequest request) =>
        request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Position ? StreamPosition.From(request.Position, request.StreamPositionKind.ToStreamPositionKind()) : null;

    private static StreamPosition? GetBefore(ParkedMessagesRequest request) =>
        request.WhichCase == ParkedMessagesRequest.WhichOneofCase.Before ? StreamPosition.From(request.Before, request.StreamPositionKind.ToStreamPositionKind()) : null;

    private static StreamPosition? GetAfter(ListMessagesRequest request) =>
        request.HasAfter ? StreamPosition.From(request.After, request.StreamPositionKind.ToStreamPositionKind()) : null;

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

    /// <summary>Runs what a consumer says of its events and turns what the connection refused into the status the contract promises.</summary>
    private static async Task ServeAsync(Func<Task> serve)
    {
        try
        {
            await serve().ConfigureAwait(false);
        }
        catch (Exception exception) when (NightingaleErrors.TryTranslate(exception, out var status))
        {
            throw status;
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

        return parsed;
    }

    private static async Task SendAsync(PersistentSubscriptionConnection connection, IServerStreamWriter<PersistentReadResponse> responseStream, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in connection.Messages.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await responseStream.WriteAsync(
                    new PersistentReadResponse { Event = new PersistentEvent { Event = message.Record.ToRecordedEvent(), RetryCount = message.RetryCount } },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception thrown) when (thrown is not RpcException
            && connection.Messages.Completion is { IsFaulted: true, Exception.InnerException: { } cause }
            && NightingaleErrors.TryTranslate(cause, out var status))
        {
            // The subscription completed the channel with a cause, which reading the channel throws as
            // it is; where the cause is a refusal, the call ends with the status the contract
            // promises for it. Only what the subscription ended with is translated, never a failure of
            // the sending itself.
            throw status;
        }
    }

    private static async Task ReceiveAsync(PersistentSubscriptionConnection connection, IAsyncStreamReader<PersistentReadRequest> requestStream, CancellationToken cancellationToken)
    {
        while (await requestStream.MoveNext(cancellationToken).ConfigureAwait(false))
        {
            var request = requestStream.Current;
            switch (request.ContentCase)
            {
                case PersistentReadRequest.ContentOneofCase.Ack:
                    await ServeAsync(() => connection.AcknowledgeAsync(ParseIds(request.Ack.Ids))).ConfigureAwait(false);
                    break;
                case PersistentReadRequest.ContentOneofCase.Nack:
                    await ServeAsync(() => connection.RefuseAsync(ParseIds(request.Nack.Ids), request.Nack.Action.ToNackAction(), request.Nack.Reason)).ConfigureAwait(false);
                    break;
                default:
                    throw NightingaleErrors.InvalidArgument("After the options, every message of a persistent read acknowledges or refuses events.");
            }
        }
    }

    // A subscription with no checkpoint yet leaves the field unset.
    private static PersistentSubscriptionConfirmed ToConfirmed(PersistentSubscriptionConnection connection)
    {
        var confirmed = new PersistentSubscriptionConfirmed { SubscriptionId = connection.ConsumerId.ToString("D"), StreamPositionKind = connection.PositionKind.ToWire() };
        if (connection.Checkpoint is { } checkpoint)
        {
            confirmed.Checkpoint = checkpoint.Value;
        }

        return confirmed;
    }
}
