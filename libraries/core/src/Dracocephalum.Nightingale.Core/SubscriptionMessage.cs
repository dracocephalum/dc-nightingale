namespace Dracocephalum.Nightingale;

/// <summary>
/// What a subscription delivers, in order: the confirmation first, then events, with the server's
/// progress notes between them. A consumer that only wants the events enumerates the subscription
/// itself; one that tracks its own progress enumerates the messages.
/// </summary>
public abstract record SubscriptionMessage
{
    private SubscriptionMessage()
    {
    }

    /// <summary>The first message: the server accepted the subscription.</summary>
    /// <param name="SubscriptionId">The server's id for this subscription.</param>
    /// <param name="StreamLast">Where the stream ended at that moment, as a <see cref="StreamRange"/>'s last: the last revision of a
    /// stream, the last event of a virtual stream, the sequence head of <c>$all</c>; <see langword="null"/> for a stream with no events yet.</param>
    public sealed record Confirmed(string SubscriptionId, StreamPosition? StreamLast) : SubscriptionMessage;

    /// <summary>An event, delivered in order.</summary>
    /// <param name="Record">The event.</param>
    public sealed record Recorded(EventRecord Record) : SubscriptionMessage;

    /// <summary>Every event up to the stream's last at that moment has been delivered; what follows is live.</summary>
    /// <param name="StreamLast">Where the stream ended at that moment; <see langword="null"/> for a stream with no events yet.</param>
    /// <param name="At">When the server noted it.</param>
    public sealed record CaughtUp(StreamPosition? StreamLast, DateTimeOffset At) : SubscriptionMessage;

    /// <summary>The stream grew faster than this subscription consumed; a <see cref="CaughtUp"/> follows once it has caught up again.</summary>
    /// <param name="StreamLast">Where the stream ended at that moment.</param>
    /// <param name="EventsBehind">How many events lie between the last delivered one and the stream's last.</param>
    /// <param name="At">When the server noted it.</param>
    public sealed record FellBehind(StreamPosition StreamLast, long EventsBehind, DateTimeOffset At) : SubscriptionMessage;

    /// <summary>The position the server has read to without an event to deliver, so a checkpoint can advance.</summary>
    /// <param name="Position">The position.</param>
    /// <param name="At">When the server noted it.</param>
    public sealed record Checkpoint(StreamPosition Position, DateTimeOffset At) : SubscriptionMessage;
}
