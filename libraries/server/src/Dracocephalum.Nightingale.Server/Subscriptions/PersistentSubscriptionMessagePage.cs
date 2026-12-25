namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>A page of a persistent subscription's parked or outbox messages.</summary>
/// <typeparam name="TMessage">The kind of message.</typeparam>
/// <param name="PositionKind">The kind of position the subscription counts in: which of a message's numbers the page is ordered by and a message is told by.</param>
/// <param name="Messages">The messages, in that order.</param>
internal sealed record PersistentSubscriptionMessagePage<TMessage>(StreamPositionKind PositionKind, IReadOnlyList<TMessage> Messages);
