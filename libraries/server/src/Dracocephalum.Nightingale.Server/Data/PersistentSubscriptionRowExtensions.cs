namespace Dracocephalum.Nightingale.Server.Data;

/// <summary>What the subscription repository reads off its rows: a subscription's row as its definition and its live snapshot, a lease's as its holder.</summary>
internal static class PersistentSubscriptionRowExtensions
{
    /// <summary>The subscription the row defines, under the names it was created with.</summary>
    public static PersistentSubscriptionDefinition ToDefinition(this PersistentSubscription row)
    {
        // The start is of the kind the row keeps; a row that states none leaves it to the stream.
        StreamPosition from = row.Start is { } start ? StreamPosition.From(start) : StreamPosition.End;
        var settings = new PersistentSubscriptionSettings(
            row.PositionKind == StreamPositionKind.Any ? from : from.ToKind(row.PositionKind),
            TimeSpan.FromMilliseconds(row.MessageTimeoutMs),
            row.MaxRetryCount,
            row.CheckpointUpperBound,
            TimeSpan.FromMilliseconds(row.CheckpointAfterMs),
            row.CheckpointLowerBound,
            row.BufferSize,
            row.MaxSubscriberCount,
            row.ConsumerStrategy,
            FilterColumn.FromColumn(row.Filter));

        // The names are the row's own: a case-insensitive database finds the row under another
        // spelling, and the subscription still goes by the names it was created with.
        return new PersistentSubscriptionDefinition(row.Stream, row.Name, settings, row.Checkpoint.ToPosition(row)) { Id = row.Id, TenantId = row.TenantId };
    }

    /// <summary>
    /// The row's snapshot, while the subscription's lease is held. Without a holder the columns are
    /// what an instance that stopped without clearing them left behind, and say nothing.
    /// </summary>
    public static PersistentSubscriptionLive? ToLive(this PersistentSubscription row, LeaseHolder? holder) =>
        holder is null || row.LiveSnapshotAt is not { } asOf
            ? null
            : new PersistentSubscriptionLive(
                row.LiveConnectedAt ?? asOf,
                row.LiveInFlightCount ?? 0,
                row.LiveAwaitingRetryCount ?? 0,
                row.LiveConsumerBufferSize ?? 0,
                row.LiveCheckpoint.ToPosition(row),
                row.LiveOldestInFlightAt,
                row.LiveConsumerAddress,
                asOf,
                row.LiveConsumerCount ?? 1);

    /// <summary>A number of the row's as a position, in the kind the row's subscription counts in.</summary>
    private static StreamPosition? ToPosition(this long? number, PersistentSubscription row) =>
        number is { } value ? StreamPosition.From(value, PersistentSubscriptionDefinition.GetPositionKind(row.Stream, row.PositionKind)) : null;

    /// <summary>Who holds the lease, and where that instance is reached when it said.</summary>
    public static LeaseHolder ToHolder(this Lease lease) =>
        new(lease.Owner, lease.OwnerAddress is null ? null : new Uri(lease.OwnerAddress, UriKind.Absolute));
}
