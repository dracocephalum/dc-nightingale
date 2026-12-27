namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// A message due to be delivered to a persistent subscription again, on its outbox: a parked message put back by a
/// replay. It carries every number its event has, as a parked message does, and when it is due;
/// a delivery that fails again moves it back to the parked messages.
/// </summary>
/// <param name="PersistentSubscriptionId">The persistent subscription's id.</param>
/// <param name="Sequence">The event's sequence: its number in its store partition's sequence.</param>
/// <param name="Revision">The event's revision within its own stream.</param>
/// <param name="Ordinal">The event's ordinal within the persistent subscription's virtual stream, when the subscription is numbered by ordinal.</param>
/// <param name="EventId">The event's id.</param>
/// <param name="Reason">Why it was parked, kept so a second failure keeps the history.</param>
/// <param name="Attempts">Its retry count when it was parked, which it is delivered with again.</param>
/// <param name="DueAt">When it becomes deliverable; now, for a replay.</param>
internal sealed record SubscriptionOutboxMessage(Guid PersistentSubscriptionId, long Sequence, long Revision, long? Ordinal, Guid EventId, string Reason, int Attempts, DateTimeOffset DueAt)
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
