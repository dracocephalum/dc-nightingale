using System.Threading.Channels;

namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// One consumer connected to a persistent subscription, from
/// <see cref="PersistentSubscriptionManager.ConnectAsync"/> until it is disposed: the events the
/// subscription hands it, and what it says of them. While it is open the subscription runs in this
/// instance, under its lease; disposing it gives the consumer's place back, and stops the
/// subscription here when it was the last.
/// </summary>
internal sealed class PersistentSubscriptionConnection : IAsyncDisposable
{
    /// <summary>The most ids one acknowledgement or refusal may carry.</summary>
    public const int MaxIdsPerAcknowledgement = 2000;

    private readonly PersistentSubscriptionRuntime _runtime;
    private readonly SubscriptionConsumer _consumer;
    private readonly Func<ValueTask> _leave;
    private int _left;

    internal PersistentSubscriptionConnection(PersistentSubscriptionRuntime runtime, SubscriptionConsumer consumer, Func<ValueTask> leave)
    {
        _runtime = runtime;
        _consumer = consumer;
        _leave = leave;
    }

    /// <summary>Gets the consumer's id within the subscription, for the life of the connection.</summary>
    public Guid ConsumerId => _consumer.Id;

    /// <summary>Gets the kind of position the subscription counts in.</summary>
    public StreamPositionKind PositionKind => _runtime.Definition.GetPositionKind();

    /// <summary>Gets the subscription's checkpoint as the consumer connected, or <see langword="null"/> when it has none yet.</summary>
    public long? Checkpoint => _runtime.Checkpoint >= 0 ? _runtime.Checkpoint : null;

    /// <summary>
    /// Gets the events for the consumer, in delivery order. It completes when the subscription has no
    /// more for the consumer, with the cause where there is one: the subscription's settings changed,
    /// its lease went to another instance, or its tenant was disabled.
    /// </summary>
    public ChannelReader<PersistentSubscriptionMessage.Recorded> Messages => _consumer.Outgoing.Reader;

    /// <summary>Says the consumer is done with events: each is checkpointed past, in its turn.</summary>
    /// <param name="ids">The events' ids.</param>
    /// <returns>A task that completes when the subscription has taken note.</returns>
    /// <exception cref="ArgumentException">There are more ids than one acknowledgement may carry.</exception>
    public Task AcknowledgeAsync(IReadOnlyCollection<Guid> ids) => _runtime.AcknowledgeAsync(RequireFew(ids));

    /// <summary>Says the consumer could not handle events, and what is to become of them.</summary>
    /// <param name="ids">The events' ids.</param>
    /// <param name="action">What is to become of them.</param>
    /// <param name="reason">Why, as the consumer says it.</param>
    /// <returns>A task that completes when the subscription has taken note.</returns>
    /// <exception cref="ArgumentException">There are more ids than one refusal may carry.</exception>
    public Task RefuseAsync(IReadOnlyCollection<Guid> ids, NackAction action, string reason) => _runtime.RefuseAsync(RequireFew(ids), action, reason);

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => Interlocked.Exchange(ref _left, 1) == 0 ? _leave() : ValueTask.CompletedTask;

    private static IReadOnlyCollection<Guid> RequireFew(IReadOnlyCollection<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ids.Count > MaxIdsPerAcknowledgement
            ? throw new ArgumentException($"At most {MaxIdsPerAcknowledgement} ids per acknowledgement.")
            : ids;
    }
}
