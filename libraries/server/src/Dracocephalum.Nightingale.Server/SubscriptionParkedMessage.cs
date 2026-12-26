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
internal sealed record SubscriptionParkedMessage(Guid PersistentSubscriptionId, long Sequence, long Revision, long? Ordinal, Guid EventId, string Reason, int Attempts, DateTimeOffset ParkedAt);
