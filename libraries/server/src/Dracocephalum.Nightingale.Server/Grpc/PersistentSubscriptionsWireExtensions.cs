using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Subscriptions;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>The wire forms of what the store and a running subscription say about a persistent subscription.</summary>
internal static class PersistentSubscriptionsWireExtensions
{
    /// <summary>How a subscription stands, in its wire form.</summary>
    public static Protocols.Grpc.V1.PersistentSubscriptionInfo ToInfo(this PersistentSubscriptionDescription described)
    {
        var summary = described.Summary;
        var definition = summary.Definition;
        var info = new Protocols.Grpc.V1.PersistentSubscriptionInfo
        {
            Stream = definition.Stream,
            Name = definition.Name,
            Settings = definition.Settings.ToWire(),
            CreatedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(summary.CreatedAt),
            ParkedCount = summary.ParkedCount,
            OutboxCount = summary.OutboxCount,
            Running = summary.Holder is not null,
            OwnerAddress = summary.Holder?.Address?.ToString() ?? string.Empty,
            Live = summary.Live is null ? null : summary.Live.ToLiveInfo(described.IsLiveFromOwner),
        };
        if (definition.Checkpoint is { } checkpoint)
        {
            info.Checkpoint = checkpoint.Value;
        }

        if (described.LastKnownPosition is { } last)
        {
            info.LastKnownPosition = last.Value;
        }

        return info;
    }

    /// <summary>How a running subscription stands, in its wire form.</summary>
    public static Protocols.Grpc.V1.PersistentSubscriptionLiveInfo ToLiveInfo(this PersistentSubscriptionLive live, bool fromOwner)
    {
        var info = new Protocols.Grpc.V1.PersistentSubscriptionLiveInfo
        {
            ConnectedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(live.ConnectedAt),
            InFlightCount = live.InFlightCount,
            AwaitingRetryCount = live.AwaitingRetryCount,
            ConsumerBufferSize = live.ConsumerBufferSize,
            ConsumerAddress = live.ConsumerAddress ?? string.Empty,
            AsOf = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(live.AsOf),
            FromOwner = fromOwner,
            ConsumerCount = live.ConsumerCount,
        };
        foreach (var consumer in live.Consumers)
        {
            info.Consumers.Add(new ConsumerInfo
            {
                ConnectedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(consumer.ConnectedAt),
                Address = consumer.Address ?? string.Empty,
                BufferSize = consumer.BufferSize,
                InFlightCount = consumer.InFlightCount,
            });
        }

        if (live.Checkpoint is { } checkpoint)
        {
            info.Checkpoint = checkpoint.Value;
        }

        if (live.OldestInFlightAt is { } oldest)
        {
            info.OldestInFlightAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(oldest);
        }

        return info;
    }

    /// <summary>The number a parked or outbox message is told by: the one of its three the subscription goes by.</summary>
    public static long PickNumber(this StreamPositionKind by, long sequence, long revision, long? ordinal) => by switch
    {
        StreamPositionKind.Revision => revision,
        StreamPositionKind.Ordinal => ordinal ?? -1,
        _ => sequence,
    };
}
