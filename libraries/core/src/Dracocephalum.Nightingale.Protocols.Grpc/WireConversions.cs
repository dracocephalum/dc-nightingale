using System.Text.Json;
using System.Text.Json.Nodes;

using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Dracocephalum.Nightingale.Protocols.Grpc;

/// <summary>
/// Explicit mappings between the domain types and the generated wire messages, shared by the client
/// and the server so both sides agree on every conversion. Nothing here interprets the values: the
/// numbers pass through unchanged, and metadata travels as the JSON text of the object, exactly as
/// the body does, so a client gets back what it sent.
/// </summary>
public static class WireConversions
{
    /// <summary>Maps a proposed event to its wire form.</summary>
    /// <param name="eventData">The event.</param>
    /// <returns>The wire message.</returns>
    public static ProposedEvent ToProposedEvent(this EventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        return new ProposedEvent
        {
            Id = eventData.Id.ToString("D"),
            EventType = eventData.Type,
            Data = ByteString.CopyFrom(eventData.Data.Span),
            Metadata = ToMetadataBytes(eventData.Metadata),
            BinaryData = ToBytes(eventData.BinaryData),
        };
    }

    /// <summary>Maps a wire proposed event to the domain type.</summary>
    /// <param name="proposed">The wire message.</param>
    /// <returns>The event.</returns>
    /// <exception cref="FormatException">The id is not a UUID.</exception>
    /// <exception cref="JsonException">The metadata is not a JSON object.</exception>
    public static EventData ToEventData(this ProposedEvent proposed)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        return new EventData(
            Guid.ParseExact(proposed.Id, "D"),
            proposed.EventType,
            proposed.Data.Memory,
            proposed.Metadata.IsEmpty ? null : ParseMetadata(proposed.Metadata),
            proposed.BinaryData.Memory);
    }

    /// <summary>Maps a stored event to its wire form.</summary>
    /// <param name="record">The event.</param>
    /// <returns>The wire message.</returns>
    public static RecordedEvent ToRecordedEvent(this EventRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var recorded = new RecordedEvent
        {
            Id = record.Id.ToString("D"),
            Stream = record.Stream,
            Revision = record.Revision,
            Sequence = record.Sequence,
            EventType = record.Type,
            Created = Timestamp.FromDateTimeOffset(record.Created),
            Data = ByteString.CopyFrom(record.Data.Span),
            Metadata = ToMetadataBytes(record.Metadata),
            BinaryData = ToBytes(record.BinaryData),
        };
        if (record.Ordinal is { } ordinal)
        {
            recorded.Ordinal = ordinal;
        }

        return recorded;
    }

    /// <summary>Maps a wire recorded event to the domain type.</summary>
    /// <param name="recorded">The wire message.</param>
    /// <returns>The event.</returns>
    /// <exception cref="FormatException">The id is not a UUID.</exception>
    /// <exception cref="JsonException">The metadata is not a JSON object.</exception>
    public static EventRecord ToEventRecord(this RecordedEvent recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        return new EventRecord(
            Guid.ParseExact(recorded.Id, "D"),
            recorded.Stream,
            recorded.Revision,
            recorded.Sequence,
            recorded.EventType,
            recorded.Created.ToDateTimeOffset(),
            recorded.Data.Memory,
            recorded.Metadata.IsEmpty ? [] : ParseMetadata(recorded.Metadata),
            recorded.HasOrdinal ? recorded.Ordinal : null,
            recorded.BinaryData.Memory);
    }

    /// <summary>Maps a kind of position to its wire form.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The wire value.</returns>
    public static Protocols.Grpc.V1.StreamPositionKind ToWire(this StreamPositionKind kind) => kind switch
    {
        StreamPositionKind.Revision => Protocols.Grpc.V1.StreamPositionKind.Revision,
        StreamPositionKind.Sequence => Protocols.Grpc.V1.StreamPositionKind.Sequence,
        StreamPositionKind.Ordinal => Protocols.Grpc.V1.StreamPositionKind.Ordinal,
        _ => Protocols.Grpc.V1.StreamPositionKind.Any,
    };

    /// <summary>Maps a wire kind of position to the domain type; one this version does not know is not stated.</summary>
    /// <param name="kind">The wire value.</param>
    /// <returns>The kind.</returns>
    public static StreamPositionKind ToStreamPositionKind(this Protocols.Grpc.V1.StreamPositionKind kind) => kind switch
    {
        Protocols.Grpc.V1.StreamPositionKind.Revision => StreamPositionKind.Revision,
        Protocols.Grpc.V1.StreamPositionKind.Sequence => StreamPositionKind.Sequence,
        Protocols.Grpc.V1.StreamPositionKind.Ordinal => StreamPositionKind.Ordinal,
        _ => StreamPositionKind.Any,
    };

    /// <summary>Maps a reading direction to its wire form.</summary>
    /// <param name="direction">The direction.</param>
    /// <returns>The wire value.</returns>
    public static ReadDirection ToWire(this Direction direction) =>
        direction == Direction.Backwards ? ReadDirection.Backwards : ReadDirection.Forwards;

    /// <summary>Maps a wire reading direction to the domain type.</summary>
    /// <param name="direction">The wire value.</param>
    /// <returns>The direction.</returns>
    public static Direction ToDirection(this ReadDirection direction) =>
        direction == ReadDirection.Backwards ? Direction.Backwards : Direction.Forwards;

    /// <summary>Maps what a consumer asks for an event it refused to its wire form.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The wire value.</returns>
    public static Protocols.Grpc.V1.NackAction ToWire(this NackAction action) => action switch
    {
        NackAction.Park => Protocols.Grpc.V1.NackAction.Park,
        NackAction.Skip => Protocols.Grpc.V1.NackAction.Skip,
        _ => Protocols.Grpc.V1.NackAction.Retry,
    };

    /// <summary>Maps a wire action for a refused event to the domain type; one this version does not know is a retry.</summary>
    /// <param name="action">The wire value.</param>
    /// <returns>The action.</returns>
    public static NackAction ToNackAction(this Protocols.Grpc.V1.NackAction action) => action switch
    {
        Protocols.Grpc.V1.NackAction.Park => NackAction.Park,
        Protocols.Grpc.V1.NackAction.Skip => NackAction.Skip,
        _ => NackAction.Retry,
    };

    /// <summary>
    /// Maps a filter from the wire, checking it as the server does: it looks at the stream name or
    /// the event type, and has prefixes, a regular expression or exact values, one of the three.
    /// </summary>
    /// <param name="filter">The wire message.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">The filter is not one the server runs; the message says why.</exception>
    public static EventFilter ToEventFilter(this Filter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var expression = filter.KindCase switch
        {
            Filter.KindOneofCase.StreamName => filter.StreamName,
            Filter.KindOneofCase.EventType => filter.EventType,
            _ => throw new ArgumentException("A filter says what it looks at: the stream name or the event type.", nameof(filter)),
        };
        var hasPrefixes = expression.Prefix.Count > 0;
        var hasRegex = expression.Regex.Length > 0;
        var hasExact = expression.Exact.Count > 0;
        if ((hasPrefixes ? 1 : 0) + (hasRegex ? 1 : 0) + (hasExact ? 1 : 0) != 1)
        {
            throw new ArgumentException("A filter has prefixes, a regular expression or exact values: one of the three.", nameof(filter));
        }

        var byStreamName = filter.KindCase == Filter.KindOneofCase.StreamName;
        return (byStreamName, hasRegex, hasExact) switch
        {
            (true, true, _) => StreamFilter.RegularExpression(expression.Regex),
            (true, _, true) => StreamFilter.Category([.. expression.Exact]),
            (true, _, _) => StreamFilter.Prefix([.. expression.Prefix]),
            (false, true, _) => EventTypeFilter.RegularExpression(expression.Regex),
            (false, _, true) => EventTypeFilter.Type([.. expression.Exact]),
            (false, _, _) => EventTypeFilter.Prefix([.. expression.Prefix]),
        };
    }

    /// <summary>Maps a filter to its wire form.</summary>
    /// <param name="filter">The filter.</param>
    /// <param name="checkpointInterval">After how many positions examined without an event to deliver a subscription is sent a checkpoint; 0 for the server's default.</param>
    /// <returns>The wire message.</returns>
    public static Filter ToWire(this EventFilter filter, uint checkpointInterval = 0)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var expression = new Expression();
        if (filter.Regex is not null)
        {
            expression.Regex = filter.Regex;
        }
        else
        {
            expression.Prefix.AddRange(filter.Prefixes);
            expression.Exact.AddRange(filter.Exact);
        }

        var wire = new Filter { CheckpointInterval = checkpointInterval };
        if (filter.Target == EventFilterTarget.StreamName)
        {
            wire.StreamName = expression;
        }
        else
        {
            wire.EventType = expression;
        }

        return wire;
    }

    /// <summary>Maps a credential role to its wire form.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The wire value.</returns>
    public static Protocols.Grpc.V1.CredentialRole ToWire(this CredentialRole role) => role switch
    {
        CredentialRole.Ops => Protocols.Grpc.V1.CredentialRole.Ops,
        CredentialRole.Admin => Protocols.Grpc.V1.CredentialRole.Admin,
        _ => Protocols.Grpc.V1.CredentialRole.User,
    };

    /// <summary>Maps a credential role from its wire form; unspecified is <see langword="null"/>, for a caller to default or keep.</summary>
    /// <param name="role">The wire value.</param>
    /// <returns>The role, or <see langword="null"/> when unspecified.</returns>
    public static CredentialRole? ToCredentialRole(this Protocols.Grpc.V1.CredentialRole role) => role switch
    {
        Protocols.Grpc.V1.CredentialRole.User => CredentialRole.User,
        Protocols.Grpc.V1.CredentialRole.Ops => CredentialRole.Ops,
        Protocols.Grpc.V1.CredentialRole.Admin => CredentialRole.Admin,
        _ => null,
    };

    /// <summary>Maps a credential from its wire form.</summary>
    /// <param name="info">The wire credential.</param>
    /// <returns>The credential.</returns>
    public static CredentialInfo ToCredentialInfo(this Protocols.Grpc.V1.CredentialInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new CredentialInfo(
            info.Name,
            info.Role.ToCredentialRole() ?? CredentialRole.User,
            info.Tenant.Length == 0 ? null : Guid.Parse(info.Tenant),
            info.Disabled,
            info.CreatedAt?.ToDateTimeOffset() ?? default,
            info.PasswordChangedAt?.ToDateTimeOffset() ?? default,
            info.LockedUntil?.ToDateTimeOffset());
    }

    /// <summary>Maps a tenant from its wire form.</summary>
    /// <param name="info">The wire tenant.</param>
    /// <returns>The tenant.</returns>
    public static TenantInfo ToTenantInfo(this Protocols.Grpc.V1.TenantInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new TenantInfo(Guid.Parse(info.Id), info.Name, info.Disabled, info.CreatedAt?.ToDateTimeOffset() ?? default);
    }

    /// <summary>Maps a consumer strategy to its wire form.</summary>
    /// <param name="strategy">The strategy.</param>
    /// <returns>The wire value.</returns>
    public static Protocols.Grpc.V1.ConsumerStrategy ToWire(this ConsumerStrategy strategy) => strategy switch
    {
        ConsumerStrategy.Pinned => Protocols.Grpc.V1.ConsumerStrategy.Pinned,
        ConsumerStrategy.DispatchToSingle => Protocols.Grpc.V1.ConsumerStrategy.DispatchToSingle,
        ConsumerStrategy.PinnedByCorrelation => Protocols.Grpc.V1.ConsumerStrategy.PinnedByCorrelation,
        _ => Protocols.Grpc.V1.ConsumerStrategy.RoundRobin,
    };

    /// <summary>Maps a consumer strategy from its wire form; unspecified is round robin.</summary>
    /// <param name="strategy">The wire value.</param>
    /// <returns>The strategy.</returns>
    public static ConsumerStrategy ToConsumerStrategy(this Protocols.Grpc.V1.ConsumerStrategy strategy) => strategy switch
    {
        Protocols.Grpc.V1.ConsumerStrategy.Pinned => ConsumerStrategy.Pinned,
        Protocols.Grpc.V1.ConsumerStrategy.DispatchToSingle => ConsumerStrategy.DispatchToSingle,
        Protocols.Grpc.V1.ConsumerStrategy.PinnedByCorrelation => ConsumerStrategy.PinnedByCorrelation,
        _ => ConsumerStrategy.RoundRobin,
    };

    /// <summary>Maps persistent subscription settings from their wire form; unset fields take the defaults.</summary>
    /// <param name="settings">The wire message.</param>
    /// <returns>The settings.</returns>
    public static PersistentSubscriptionSettings ToPersistentSubscriptionSettings(this Protocols.Grpc.V1.PersistentSubscriptionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var defaults = PersistentSubscriptionSettings.Default;
        StreamPosition start = settings.StartCase switch
        {
            Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromStart => StreamPosition.Start,
            Protocols.Grpc.V1.PersistentSubscriptionSettings.StartOneofCase.FromPosition => StreamPosition.From(settings.FromPosition),
            _ => StreamPosition.End,
        };
        if (settings.StreamPositionKind.ToStreamPositionKind() is var kind and not StreamPositionKind.Any)
        {
            start = start.ToKind(kind);
        }

        return new PersistentSubscriptionSettings(
            start,
            settings.MessageTimeout?.ToTimeSpan() ?? defaults.MessageTimeout,
            settings.HasMaxRetryCount ? settings.MaxRetryCount : defaults.MaxRetryCount,
            settings.CheckpointUpperBound > 0 ? settings.CheckpointUpperBound : defaults.CheckpointUpperBound,
            settings.CheckpointAfter?.ToTimeSpan() ?? defaults.CheckpointAfter,
            settings.CheckpointLowerBound > 0 ? settings.CheckpointLowerBound : defaults.CheckpointLowerBound,
            settings.BufferSize > 0 ? settings.BufferSize : defaults.BufferSize,
            settings.HasMaxSubscriberCount ? settings.MaxSubscriberCount : defaults.MaxSubscriberCount,
            settings.ConsumerStrategy.ToConsumerStrategy(),
            settings.Filter?.ToEventFilter());
    }

    /// <summary>Maps persistent subscription settings to their wire form.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The wire message.</returns>
    public static Protocols.Grpc.V1.PersistentSubscriptionSettings ToWire(this PersistentSubscriptionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var wire = new Protocols.Grpc.V1.PersistentSubscriptionSettings
        {
            MessageTimeout = Duration.FromTimeSpan(settings.MessageTimeout),
            MaxRetryCount = settings.MaxRetryCount,
            CheckpointUpperBound = settings.CheckpointUpperBound,
            CheckpointAfter = Duration.FromTimeSpan(settings.CheckpointAfter),
            CheckpointLowerBound = settings.CheckpointLowerBound,
            BufferSize = settings.BufferSize,
            MaxSubscriberCount = settings.MaxSubscriberCount,
            StreamPositionKind = settings.Start.Kind.ToWire(),
            ConsumerStrategy = settings.ConsumerStrategy.ToWire(),
            Filter = settings.Filter?.ToWire(),
        };
        if (settings.Start.IsEnd)
        {
            wire.FromEnd = new Empty();
        }
        else if (settings.Start.IsStart)
        {
            wire.FromStart = new Empty();
        }
        else
        {
            wire.FromPosition = settings.Start.Value;
        }

        return wire;
    }

    /// <summary>Maps a persistent subscription's description from its wire form.</summary>
    /// <param name="info">The wire message.</param>
    /// <returns>The description.</returns>
    public static PersistentSubscriptionInfo ToPersistentSubscriptionInfo(this Protocols.Grpc.V1.PersistentSubscriptionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var settings = (info.Settings ?? new Protocols.Grpc.V1.PersistentSubscriptionSettings()).ToPersistentSubscriptionSettings();

        // A persistent subscription's numbers are of its kind, which its settings' start states.
        var kind = settings.Start.Kind;
        return new PersistentSubscriptionInfo(
            info.Stream,
            info.Name,
            settings,
            info.CreatedAt?.ToDateTimeOffset() ?? default,
            info.HasCheckpoint ? StreamPosition.From(info.Checkpoint, kind) : null,
            info.ParkedCount,
            info.OutboxCount,
            info.Running,
            info.OwnerAddress.Length == 0 ? null : new Uri(info.OwnerAddress, UriKind.Absolute),
            info.HasLastKnownPosition ? StreamPosition.From(info.LastKnownPosition, kind) : null,
            info.Live is null
                ? null
                : new PersistentSubscriptionLiveInfo(
                    info.Live.ConnectedAt?.ToDateTimeOffset() ?? default,
                    info.Live.InFlightCount,
                    info.Live.AwaitingRetryCount,
                    info.Live.ConsumerBufferSize,
                    info.Live.HasCheckpoint ? StreamPosition.From(info.Live.Checkpoint, kind) : null,
                    info.Live.OldestInFlightAt?.ToDateTimeOffset(),
                    info.Live.ConsumerAddress.Length == 0 ? null : info.Live.ConsumerAddress,
                    info.Live.AsOf?.ToDateTimeOffset() ?? default,
                    info.Live.FromOwner,
                    info.Live.ConsumerCount,
                    info.Live.Consumers.Select(consumer => new PersistentSubscriptionConsumerInfo(consumer.ConnectedAt?.ToDateTimeOffset() ?? default, consumer.Address.Length == 0 ? null : consumer.Address, consumer.BufferSize, consumer.InFlightCount)).ToList()));
    }

    /// <summary>Maps a parked message from its wire form.</summary>
    /// <param name="message">The wire message.</param>
    /// <param name="kind">The kind the message's position is, as its listing says: the persistent subscription's.</param>
    /// <returns>The parked message.</returns>
    public static ParkedMessageInfo ToParkedMessageInfo(this ParkedMessage message, StreamPositionKind kind)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new ParkedMessageInfo(StreamPosition.From(message.Position, kind), Guid.Parse(message.EventId), message.Reason, message.RetryCount, message.ParkedAt?.ToDateTimeOffset() ?? default, message.Sequence, message.Revision);
    }

    /// <summary>Maps an outbox message from its wire form.</summary>
    /// <param name="message">The wire message.</param>
    /// <param name="kind">The kind the message's position is, as its listing says: the persistent subscription's.</param>
    /// <returns>The outbox message.</returns>
    public static OutboxMessageInfo ToOutboxMessageInfo(this OutboxMessage message, StreamPositionKind kind)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new OutboxMessageInfo(StreamPosition.From(message.Position, kind), Guid.Parse(message.EventId), message.Reason, message.RetryCount, message.DueAt?.ToDateTimeOffset() ?? default, message.Sequence, message.Revision);
    }

    /// <summary>Maps a stream's metadata to its wire form. Nothing is checked here; the server checks what it stores.</summary>
    /// <param name="metadata">The metadata.</param>
    /// <returns>The wire message.</returns>
    public static Protocols.Grpc.V1.StreamMetadata ToWire(this StreamMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var wire = new Protocols.Grpc.V1.StreamMetadata { Custom = ToMetadataBytes(metadata.Custom) };
        if (metadata.MaxAge is { } maxAge)
        {
            wire.MaxAge = Duration.FromTimeSpan(maxAge);
        }

        if (metadata.MaxCount is { } maxCount)
        {
            wire.MaxCount = maxCount;
        }

        if (metadata.TruncateBefore is { } truncateBefore)
        {
            wire.TruncateBefore = truncateBefore;
        }

        if (metadata.CacheControl is { } cacheControl)
        {
            wire.CacheControl = Duration.FromTimeSpan(cacheControl);
        }

        if (metadata.TempStream is { } tempStream)
        {
            wire.TempStream = tempStream;
        }

        return wire;
    }

    /// <summary>Maps a stream's metadata from its wire form; a missing message is metadata that sets nothing.</summary>
    /// <param name="metadata">The wire message, or <see langword="null"/>.</param>
    /// <returns>The metadata.</returns>
    /// <exception cref="JsonException">The custom keys are not a JSON object.</exception>
    public static StreamMetadata ToStreamMetadata(this Protocols.Grpc.V1.StreamMetadata? metadata) =>
        metadata is null
            ? StreamMetadata.Empty
            : new StreamMetadata
            {
                MaxAge = metadata.MaxAge?.ToTimeSpan(),
                MaxCount = metadata.HasMaxCount ? metadata.MaxCount : null,
                TruncateBefore = metadata.HasTruncateBefore ? metadata.TruncateBefore : null,
                CacheControl = metadata.CacheControl?.ToTimeSpan(),
                TempStream = metadata.HasTempStream ? metadata.TempStream : null,
                Custom = metadata.Custom.IsEmpty ? null : ParseMetadata(metadata.Custom),
            };

    /// <summary>The wire form of a metadata object: its JSON text, or empty when there is nothing to say.</summary>
    /// <param name="metadata">The object, possibly null or empty.</param>
    /// <returns>The bytes.</returns>
    public static ByteString ToMetadataBytes(JsonObject? metadata) =>
        metadata is null || metadata.Count == 0
            ? ByteString.Empty
            : ByteString.CopyFromUtf8(metadata.ToJsonString(NightingaleJson.Default));

    /// <summary>The wire form of a body: the same bytes, or the shared empty value when there are none.</summary>
    private static ByteString ToBytes(ReadOnlyMemory<byte> body) =>
        body.IsEmpty ? ByteString.Empty : ByteString.CopyFrom(body.Span);

    /// <summary>Parses wire metadata back into an object.</summary>
    /// <param name="metadata">The bytes; must hold a JSON object.</param>
    /// <returns>The object.</returns>
    /// <exception cref="JsonException">The bytes are not a JSON object.</exception>
    public static JsonObject ParseMetadata(ByteString metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return JsonNode.Parse(metadata.Span) as JsonObject
            ?? throw new JsonException("Metadata is a JSON object.");
    }
}
