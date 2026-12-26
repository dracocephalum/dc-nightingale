namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// The port for what a persistent subscription keeps in the store: its definition and
/// checkpoint, found by stream and subscription name and from then on known by its id, its parked
/// messages, its outbox of messages due to be delivered again, and the lease that says which
/// instance runs it. A message is in at most one of parked and outbox. What a running subscription writes
/// is fenced by its lease: the write names the instance making it, lands only while that instance
/// holds the lease, unexpired, at the moment the write commits, and answers false otherwise. A
/// backend reports expected failures as the domain exceptions and never lets its own exception
/// types cross this interface. Why the lease fences, and what stays in memory, are
/// <c>DESIGN.md</c>, seam 5.
/// </summary>
internal interface IPersistentSubscriptionRepository
{
    /// <summary>Creates a subscription with no checkpoint.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the subscription exists.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A subscription with that name exists on the stream.</exception>
    Task CreateAsync(PersistentSubscriptionDefinition definition, CancellationToken cancellationToken);

    /// <summary>Reads a subscription.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The definition, or <see langword="null"/> when there is none.</returns>
    Task<PersistentSubscriptionDefinition?> GetAsync(string stream, string name, CancellationToken cancellationToken);

    /// <summary>Deletes a subscription, its checkpoint, its parked messages and its outbox.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when a subscription was deleted.</returns>
    Task<bool> DeleteAsync(string stream, string name, CancellationToken cancellationToken);

    /// <summary>Replaces a subscription's settings; its start and its numbering are the caller's to have left as they were.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="settings">The settings, all of them.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the subscription was there to update.</returns>
    Task<bool> UpdateSettingsAsync(Guid subscriptionId, PersistentSubscriptionSettings settings, CancellationToken cancellationToken);

    /// <summary>
    /// Writes how a running subscription stands to its row, or clears it. What is written is to be
    /// read, by a listing and by whoever is asked about a subscription it does not run, and nothing
    /// decides by it: who runs a subscription is the lease's to say, and its progress the checkpoint's.
    /// </summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="live">How the subscription stands, or <see langword="null"/> when its consumer has left.</param>
    /// <param name="owner">The instance writing, which must hold the subscription's lease.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the row is written, or the subscription was deleted meanwhile and left alone; false when the lease is not the owner's.</returns>
    Task<bool> SaveLiveAsync(Guid subscriptionId, PersistentSubscriptionLive? live, string owner, CancellationToken cancellationToken);

    /// <summary>Reads a subscription with what the store knows around it: its counts and who holds its lease.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subscription's summary, or <see langword="null"/> when there is no such subscription.</returns>
    Task<PersistentSubscriptionSummary?> DescribeAsync(string stream, string name, CancellationToken cancellationToken);

    /// <summary>Lists the subscriptions with what the store knows around each, ordered by stream and then by subscription.</summary>
    /// <param name="stream">The stream whose subscriptions are listed, or <see langword="null"/> for every subscription.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summaries.</returns>
    Task<IReadOnlyList<PersistentSubscriptionSummary>> ListAsync(string? stream, CancellationToken cancellationToken);

    /// <summary>Writes the subscription's checkpoint: the last position every event up to which is done. A checkpoint only ever advances; one behind the row's is left unwritten.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="checkpoint">The position, in the kind the subscription counts in.</param>
    /// <param name="owner">The instance writing, which must hold the subscription's lease.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the checkpoint is written, or needed no writing; false when the lease is not the owner's.</returns>
    Task<bool> SaveCheckpointAsync(Guid subscriptionId, StreamPosition checkpoint, string owner, CancellationToken cancellationToken);

    /// <summary>
    /// Parks a message: it is done for the subscription's checkpoint and kept until a replay. A message
    /// on the outbox that is parked is moved back: its outbox row goes with the same write.
    /// </summary>
    /// <param name="message">The parked message.</param>
    /// <param name="owner">The instance writing, which must hold the subscription's lease.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the row exists, or the subscription was deleted meanwhile; false when the lease is not the owner's.</returns>
    Task<bool> ParkAsync(SubscriptionParkedMessage message, string owner, CancellationToken cancellationToken);

    /// <summary>
    /// Moves parked messages to the outbox, due at once: all of the subscription's, or the one with a
    /// number. Idempotent: a message already on the outbox is counted and left where it is.
    /// </summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="number">The message's number, or <see langword="null"/> for all.</param>
    /// <param name="by">Which of the message's numbers <paramref name="number"/> is: the one the subscription speaks.</param>
    /// <param name="dueAt">When the moved messages become deliverable.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages are on the outbox as a result.</returns>
    Task<int> ReplayAsync(Guid subscriptionId, long? number, StreamPositionKind by, DateTimeOffset dueAt, CancellationToken cancellationToken);

    /// <summary>Moves every parked message below a number to the outbox, as <see cref="ReplayAsync"/> moves all or one.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="before">The number the moved messages are below.</param>
    /// <param name="by">Which of a message's numbers <paramref name="before"/> is: the one the subscription speaks.</param>
    /// <param name="dueAt">When the moved messages become deliverable.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages below the number are on the outbox as a result.</returns>
    Task<int> ReplayBeforeAsync(Guid subscriptionId, long before, StreamPositionKind by, DateTimeOffset dueAt, CancellationToken cancellationToken);

    /// <summary>Removes parked messages for good: all of the subscription's, the one with a number, or every one below a number.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="number">The message's number, or <see langword="null"/>.</param>
    /// <param name="before">The number the removed messages are below, or <see langword="null"/>; with neither, all are removed.</param>
    /// <param name="by">Which of a message's numbers the two are: the one the subscription speaks.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    Task<int> SkipAsync(Guid subscriptionId, long? number, long? before, StreamPositionKind by, CancellationToken cancellationToken);

    /// <summary>Lists a subscription's parked messages in the order of the number the subscription speaks, a page at a time.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="by">Which of a message's numbers orders the page and <paramref name="after"/> is.</param>
    /// <param name="after">Only messages above this number, or <see langword="null"/> from the first.</param>
    /// <param name="limit">The most messages to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    Task<IReadOnlyList<SubscriptionParkedMessage>> ListParkedAsync(Guid subscriptionId, StreamPositionKind by, long? after, int limit, CancellationToken cancellationToken);

    /// <summary>Lists the messages on a subscription's outbox the same way.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="by">Which of a message's numbers orders the page and <paramref name="after"/> is.</param>
    /// <param name="after">Only messages above this number, or <see langword="null"/> from the first.</param>
    /// <param name="limit">The most messages to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    Task<IReadOnlyList<SubscriptionOutboxMessage>> ListOutboxAsync(Guid subscriptionId, StreamPositionKind by, long? after, int limit, CancellationToken cancellationToken);

    /// <summary>The outbox messages due by a moment, in the order they became due.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="now">The moment.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The messages.</returns>
    Task<IReadOnlyList<SubscriptionOutboxMessage>> DueAsync(Guid subscriptionId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Removes a message from the outbox: it was delivered and is done, or its event is gone.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="sequence">The event's sequence, the row's key.</param>
    /// <param name="owner">The instance writing, which must hold the subscription's lease.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the row is gone; false when the lease is not the owner's.</returns>
    Task<bool> DequeueAsync(Guid subscriptionId, long sequence, string owner, CancellationToken cancellationToken);

    /// <summary>
    /// Takes or renews a lease. A lease that is free, expired, or already the owner's is granted;
    /// one another owner holds is not. The owner's address is written with the lease, so whoever
    /// is refused can be told where the owner is.
    /// </summary>
    /// <param name="name">What is leased: a name its owner makes up, a subscription's from its id.</param>
    /// <param name="owner">The instance asking.</param>
    /// <param name="ownerAddress">Where the instance asking is reached, or <see langword="null"/> when it advertises none.</param>
    /// <param name="duration">How long the lease lasts from now.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="null"/> when granted; otherwise who holds it.</returns>
    Task<LeaseHolder?> AcquireLeaseAsync(string name, string owner, Uri? ownerAddress, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>Who holds a lease, if anyone does and it has not expired.</summary>
    /// <param name="name">What is leased.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The holder, or <see langword="null"/> when the lease is free or expired.</returns>
    Task<LeaseHolder?> LeaseHolderAsync(string name, CancellationToken cancellationToken);

    /// <summary>Releases a lease the owner holds; a lease held by someone else is left alone.</summary>
    /// <param name="name">What is leased.</param>
    /// <param name="owner">The instance releasing.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the lease is released.</returns>
    Task ReleaseLeaseAsync(string name, string owner, CancellationToken cancellationToken);
}
