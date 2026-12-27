namespace Dracocephalum.Nightingale.Server.Data;

/// <summary>The filters the persistent subscription repository puts on a query of a subscription's parked messages or of its outbox.</summary>
internal static class SubscriptionMessageQueryExtensions
{
    private const string KindNotStated = "A parked or outbox message is found by a position of the kind its persistent subscription speaks, never by one of no stated kind.";

    /// <summary>The parked messages of one persistent subscription.</summary>
    public static IQueryable<SubscriptionParkedEvent> FilterByPersistentSubscription(this IQueryable<SubscriptionParkedEvent> parked, Guid subscriptionId) =>
        parked.Where(row => row.PersistentSubscriptionId == subscriptionId);

    /// <summary>The outbox of one persistent subscription.</summary>
    public static IQueryable<SubscriptionOutboxEntry> FilterByPersistentSubscription(this IQueryable<SubscriptionOutboxEntry> queued, Guid subscriptionId) =>
        queued.Where(row => row.PersistentSubscriptionId == subscriptionId);

    /// <summary>The parked messages at a position, before a position, or all of them when neither is given.</summary>
    public static IQueryable<SubscriptionParkedEvent> FilterByPosition(this IQueryable<SubscriptionParkedEvent> parked, StreamPosition? position, StreamPosition? before)
    {
        if (position is { } wanted)
        {
            var number = wanted.Value;
            parked = wanted.Kind switch
            {
                StreamPositionKind.Revision => parked.Where(row => row.Revision == number),
                StreamPositionKind.Ordinal => parked.Where(row => row.Ordinal == number),
                StreamPositionKind.Sequence => parked.Where(row => row.Sequence == number),
                _ => throw new ArgumentException(KindNotStated, nameof(position)),
            };
        }

        if (before is { } below)
        {
            var number = below.Value;
            parked = below.Kind switch
            {
                StreamPositionKind.Revision => parked.Where(row => row.Revision < number),
                StreamPositionKind.Ordinal => parked.Where(row => row.Ordinal < number),
                StreamPositionKind.Sequence => parked.Where(row => row.Sequence < number),
                _ => throw new ArgumentException(KindNotStated, nameof(before)),
            };
        }

        return parked;
    }

    /// <summary>The parked messages from a position on, in the order of that position's kind.</summary>
    public static IQueryable<SubscriptionParkedEvent> OrderFrom(this IQueryable<SubscriptionParkedEvent> parked, StreamPosition from)
    {
        var number = from.Value;
        return from.Kind switch
        {
            StreamPositionKind.Revision => parked.Where(row => row.Revision >= number).OrderBy(row => row.Revision),
            StreamPositionKind.Ordinal => parked.Where(row => row.Ordinal >= number).OrderBy(row => row.Ordinal),
            StreamPositionKind.Sequence => parked.Where(row => row.Sequence >= number).OrderBy(row => row.Sequence),
            _ => throw new ArgumentException(KindNotStated, nameof(from)),
        };
    }

    /// <summary>The outbox entries at a position, before a position, or all of them when neither is given.</summary>
    public static IQueryable<SubscriptionOutboxEntry> FilterByPosition(this IQueryable<SubscriptionOutboxEntry> queued, StreamPosition? position, StreamPosition? before)
    {
        if (position is { } wanted)
        {
            var number = wanted.Value;
            queued = wanted.Kind switch
            {
                StreamPositionKind.Revision => queued.Where(row => row.Revision == number),
                StreamPositionKind.Ordinal => queued.Where(row => row.Ordinal == number),
                StreamPositionKind.Sequence => queued.Where(row => row.Sequence == number),
                _ => throw new ArgumentException(KindNotStated, nameof(position)),
            };
        }

        if (before is { } below)
        {
            var number = below.Value;
            queued = below.Kind switch
            {
                StreamPositionKind.Revision => queued.Where(row => row.Revision < number),
                StreamPositionKind.Ordinal => queued.Where(row => row.Ordinal < number),
                StreamPositionKind.Sequence => queued.Where(row => row.Sequence < number),
                _ => throw new ArgumentException(KindNotStated, nameof(before)),
            };
        }

        return queued;
    }

    /// <summary>The outbox entries from a position on, in the order of that position's kind.</summary>
    public static IQueryable<SubscriptionOutboxEntry> OrderFrom(this IQueryable<SubscriptionOutboxEntry> queued, StreamPosition from)
    {
        var number = from.Value;
        return from.Kind switch
        {
            StreamPositionKind.Revision => queued.Where(row => row.Revision >= number).OrderBy(row => row.Revision),
            StreamPositionKind.Ordinal => queued.Where(row => row.Ordinal >= number).OrderBy(row => row.Ordinal),
            StreamPositionKind.Sequence => queued.Where(row => row.Sequence >= number).OrderBy(row => row.Sequence),
            _ => throw new ArgumentException(KindNotStated, nameof(from)),
        };
    }
}
