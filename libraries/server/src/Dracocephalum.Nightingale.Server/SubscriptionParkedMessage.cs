namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// A message a persistent subscription could not process: parked after its retries or on the consumer's request,
/// kept as one row per persistent subscription and event until a replay moves it to the subscription's outbox. It
/// carries every number the event has, so it can be addressed by whichever one the persistent subscription
/// speaks: the sequence, which is also its key, the revision within its stream, and its
/// ordinal when it was read under ordinal numbering.
/// </summary>
/// <param name="PersistentSubscriptionId">The persistent subscription's id.</param>
/// <param name="Sequence">The event's sequence: its number in its store partition's sequence.</param>
/// <param name="Revision">The event's revision within its own stream.</param>
/// <param name="Ordinal">The event's ordinal within the persistent subscription's virtual stream, when the subscription is numbered by ordinal.</param>
/// <param name="EventId">The event's id.</param>
/// <param name="Reason">Why it was parked: the consumer's reason, or the retry limit.</param>
/// <param name="Attempts">Its retry count when it was parked: how many times it had been delivered again.</param>
/// <param name="ParkedAt">When it was parked.</param>
internal sealed record SubscriptionParkedMessage(Guid PersistentSubscriptionId, long Sequence, long Revision, long? Ordinal, Guid EventId, string Reason, int Attempts, DateTimeOffset ParkedAt)
{
    /// <summary>The message's position in the numbering a persistent subscription speaks: the one of its three numbers that is of that kind.</summary>
    /// <param name="kind">The subscription's kind of position; not <see cref="StreamPositionKind.Any"/>.</param>
    /// <returns>The position.</returns>
    /// <exception cref="InvalidOperationException">The kind is an ordinal and the message has none.</exception>
    public StreamPosition GetPosition(StreamPositionKind kind) => kind switch
    {
        StreamPositionKind.Revision => StreamPosition.Revision.From(Revision),
        StreamPositionKind.Sequence => StreamPosition.Sequence.From(Sequence),
        StreamPositionKind.Ordinal => StreamPosition.Ordinal.From(Ordinal ?? throw new InvalidOperationException($"The message at sequence {Sequence} has no ordinal, where its persistent subscription is numbered by ordinal.")),
        _ => throw new ArgumentException("A message has a position of a kind a persistent subscription has, never of Any.", nameof(kind)),
    };
}
