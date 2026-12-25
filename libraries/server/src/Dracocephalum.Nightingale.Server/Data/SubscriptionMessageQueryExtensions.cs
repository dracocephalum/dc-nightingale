namespace Dracocephalum.Nightingale.Server.Data;

/// <summary>The filters the persistent subscription repository puts on a query of a subscription's parked messages or of its outbox.</summary>
internal static class SubscriptionMessageQueryExtensions
{
    /// <summary>The parked messages of one persistent subscription.</summary>
    public static IQueryable<SubscriptionParkedEvent> FilterByPersistentSubscription(this IQueryable<SubscriptionParkedEvent> parked, Guid subscriptionId) =>
        parked.Where(row => row.PersistentSubscriptionId == subscriptionId);

    /// <summary>The outbox of one persistent subscription.</summary>
    public static IQueryable<SubscriptionOutboxEntry> FilterByPersistentSubscription(this IQueryable<SubscriptionOutboxEntry> queued, Guid subscriptionId) =>
        queued.Where(row => row.PersistentSubscriptionId == subscriptionId);

    /// <summary>The parked messages at a number, below a number, or all of them when neither is given, in the numbering named.</summary>
    public static IQueryable<SubscriptionParkedEvent> FilterByNumber(this IQueryable<SubscriptionParkedEvent> parked, long? number, long? before, StreamPositionKind by)
    {
        if (number is { } wanted)
        {
            parked = by switch
            {
                StreamPositionKind.Revision => parked.Where(row => row.Revision == wanted),
                StreamPositionKind.Ordinal => parked.Where(row => row.Ordinal == wanted),
                _ => parked.Where(row => row.Position == wanted),
            };
        }

        if (before is { } below)
        {
            parked = by switch
            {
                StreamPositionKind.Revision => parked.Where(row => row.Revision < below),
                StreamPositionKind.Ordinal => parked.Where(row => row.Ordinal < below),
                _ => parked.Where(row => row.Position < below),
            };
        }

        return parked;
    }

    /// <summary>The outbox entries at a number, below a number, or all of them when neither is given, in the numbering named.</summary>
    public static IQueryable<SubscriptionOutboxEntry> FilterByNumber(this IQueryable<SubscriptionOutboxEntry> queued, long? number, long? before, StreamPositionKind by)
    {
        if (number is { } wanted)
        {
            queued = by switch
            {
                StreamPositionKind.Revision => queued.Where(row => row.Revision == wanted),
                StreamPositionKind.Ordinal => queued.Where(row => row.Ordinal == wanted),
                _ => queued.Where(row => row.Position == wanted),
            };
        }

        if (before is { } below)
        {
            queued = by switch
            {
                StreamPositionKind.Revision => queued.Where(row => row.Revision < below),
                StreamPositionKind.Ordinal => queued.Where(row => row.Ordinal < below),
                _ => queued.Where(row => row.Position < below),
            };
        }

        return queued;
    }
}
