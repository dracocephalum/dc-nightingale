namespace Dracocephalum.Nightingale;

/// <summary>
/// A persistent-subscription group as the server describes it: what it was created with, how far
/// it has come, what is set aside, where it runs and how it stands there. A listing has all of
/// it for every group but <see cref="LastKnownPosition"/>, which is only in the answer about one
/// group; <see cref="Live"/> in a listing is a few seconds old.
/// </summary>
/// <remarks>
/// The name is the contract's, kept on purpose: the reference client says "persistent subscription" and
/// "group", and so do the wire and the client here. The server's own types say "subscription group".
/// </remarks>
/// <param name="Stream">The stream, <c>$all</c>, or a virtual stream, as the group was created with it.</param>
/// <param name="Group">The group name, as the group was created with it.</param>
/// <param name="Settings">The group's settings, whose start states the group's kind of position.</param>
/// <param name="CreatedAt">When the group was created.</param>
/// <param name="Checkpoint">The last position every event up to which is done, of the group's kind; <see langword="null"/> when none is yet.</param>
/// <param name="ParkedCount">How many messages are parked.</param>
/// <param name="OutboxCount">How many messages wait on the outbox, to be delivered ahead of the stream.</param>
/// <param name="Running">Whether an instance runs the group now, which it does while a consumer is connected.</param>
/// <param name="OwnerAddress">Where the instance that runs the group is reached; <see langword="null"/> when none runs it or it advertises no address.</param>
/// <param name="LastKnownPosition">Where the group's stream ends, of the group's kind; <see langword="null"/> in a listing, and when the stream holds nothing.</param>
/// <param name="Live">How the running group stands; <see langword="null"/> when the group is not running.</param>
public sealed record PersistentSubscriptionInfo(
    string Stream,
    string Group,
    GroupSettings Settings,
    DateTimeOffset CreatedAt,
    StreamPosition? Checkpoint,
    long ParkedCount,
    long OutboxCount,
    bool Running,
    Uri? OwnerAddress,
    StreamPosition? LastKnownPosition = null,
    PersistentSubscriptionLiveInfo? Live = null);
