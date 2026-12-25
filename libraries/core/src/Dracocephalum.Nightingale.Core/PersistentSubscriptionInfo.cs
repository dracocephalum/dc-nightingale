namespace Dracocephalum.Nightingale;

/// <summary>
/// A persistent subscription as the server describes it: what it was created with, how far
/// it has come, what is set aside, where it runs and how it stands there. A listing has all of
/// it for every subscription but <see cref="LastKnownPosition"/>, which is only in the answer about one
/// subscription; <see cref="Live"/> in a listing is a few seconds old.
/// </summary>
/// <param name="Stream">The stream, <c>$all</c>, or a virtual stream, as the subscription was created with it.</param>
/// <param name="Name">The name, as the subscription was created with it.</param>
/// <param name="Settings">The subscription's settings, whose start states the subscription's kind of position.</param>
/// <param name="CreatedAt">When the subscription was created.</param>
/// <param name="Checkpoint">The last position every event up to which is done, of the subscription's kind; <see langword="null"/> when none is yet.</param>
/// <param name="ParkedCount">How many messages are parked.</param>
/// <param name="OutboxCount">How many messages wait on the outbox, to be delivered ahead of the stream.</param>
/// <param name="Running">Whether an instance runs the subscription now, which it does while a consumer is connected.</param>
/// <param name="OwnerAddress">Where the instance that runs the subscription is reached; <see langword="null"/> when none runs it or it advertises no address.</param>
/// <param name="LastKnownPosition">Where the subscription's stream ends, of the subscription's kind; <see langword="null"/> in a listing, and when the stream holds nothing.</param>
/// <param name="Live">How the running subscription stands; <see langword="null"/> when the subscription is not running.</param>
public sealed record PersistentSubscriptionInfo(
    string Stream,
    string Name,
    PersistentSubscriptionSettings Settings,
    DateTimeOffset CreatedAt,
    StreamPosition? Checkpoint,
    long ParkedCount,
    long OutboxCount,
    bool Running,
    Uri? OwnerAddress,
    StreamPosition? LastKnownPosition = null,
    PersistentSubscriptionLiveInfo? Live = null);
