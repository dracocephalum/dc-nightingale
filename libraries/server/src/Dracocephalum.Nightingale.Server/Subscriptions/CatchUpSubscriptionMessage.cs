namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// What a <see cref="CatchUpSubscription"/> delivers, in order: an event, or, under a filter, a
/// checkpoint over a stretch that held nothing for it. The two cases are the client's
/// <see cref="SubscriptionMessage.Recorded"/> and <see cref="SubscriptionMessage.Checkpoint"/>,
/// under their names, as the server's own type: what a persistent subscription does with them is not what a client
/// is sent (<c>TODO.md</c>).
/// </summary>
internal abstract record CatchUpSubscriptionMessage
{
    private CatchUpSubscriptionMessage()
    {
    }

    /// <summary>An event, delivered in order.</summary>
    /// <param name="Record">The event.</param>
    public sealed record Recorded(EventRecord Record) : CatchUpSubscriptionMessage;

    /// <summary>
    /// The sequence position the subscription has examined to without an event to deliver: the
    /// end of a stretch of <c>$all</c> a filter kept nothing of. It is what lets a persistent subscription's
    /// checkpoint advance over a quiet stretch without delivering anything, and it comes in order
    /// with the events, so that whoever reads it knows every event before it has been handed over
    /// already.
    /// </summary>
    /// <param name="Position">The last position examined, a sequence position.</param>
    public sealed record Checkpoint(StreamPosition Position) : CatchUpSubscriptionMessage;
}
