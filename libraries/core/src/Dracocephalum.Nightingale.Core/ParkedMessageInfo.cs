namespace Dracocephalum.Nightingale;

/// <summary>
/// A message a persistent subscription has parked, as the server lists it: which event,
/// why, and at which retry count. The event itself is read from its stream by its position.
/// </summary>
/// <param name="Position">The message's position in what the persistent subscription reads, of the subscription's kind, the one a replay or a skip takes: a revision for a subscription over a stream, a sequence over <c>$all</c> or a virtual stream, an ordinal for a subscription created by ordinal.</param>
/// <param name="EventId">The event's id.</param>
/// <param name="Reason">Why it was parked: the consumer's reason, or that its retries were spent.</param>
/// <param name="RetryCount">Its retry count when it was parked: how many times it had been delivered again. A replay delivers it with this count.</param>
/// <param name="ParkedAt">When it was parked.</param>
/// <param name="Sequence">The event's sequence: its number in its store partition's sequence.</param>
/// <param name="Revision">The event's revision within its own stream.</param>
public sealed record ParkedMessageInfo(StreamPosition Position, Guid EventId, string Reason, int RetryCount, DateTimeOffset ParkedAt, long Sequence, long Revision);
