namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// A change to a persistent subscription's settings: each setting is a new value, or unset to
/// keep the one it has. Where a subscription starts, the kind of position it counts in and its
/// filter are fixed when it is created; a change may state them, and is refused unless they are
/// what the subscription already has.
/// </summary>
internal sealed record PersistentSubscriptionSettingsChange
{
    /// <summary>Gets the start the caller states, which must be the subscription's own.</summary>
    public StreamPosition? Start { get; init; }

    /// <summary>Gets the kind of position the caller states, which must be the subscription's own; <see cref="StreamPositionKind.Any"/> states none.</summary>
    public StreamPositionKind PositionKind { get; init; }

    /// <summary>Gets a value indicating whether the caller states a filter, which a change never may.</summary>
    public bool HasFilter { get; init; }

    /// <summary>Gets how long a delivered event may stay unacknowledged before it is delivered again.</summary>
    public TimeSpan? MessageTimeout { get; init; }

    /// <summary>Gets how many times an event is delivered again before it is parked.</summary>
    public int? MaxRetryCount { get; init; }

    /// <summary>Gets how many events are done at most before the checkpoint is written.</summary>
    public int? CheckpointUpperBound { get; init; }

    /// <summary>Gets how long the checkpoint waits to be written.</summary>
    public TimeSpan? CheckpointAfter { get; init; }

    /// <summary>Gets how many events are done at least before the checkpoint is written.</summary>
    public int? CheckpointLowerBound { get; init; }

    /// <summary>Gets how many events the subscription reads ahead.</summary>
    public int? BufferSize { get; init; }

    /// <summary>Gets how many consumers the subscription allows at once; zero for no limit.</summary>
    public int? MaxSubscriberCount { get; init; }

    /// <summary>Gets how the subscription shares its events among its consumers.</summary>
    public ConsumerStrategy? ConsumerStrategy { get; init; }
}
