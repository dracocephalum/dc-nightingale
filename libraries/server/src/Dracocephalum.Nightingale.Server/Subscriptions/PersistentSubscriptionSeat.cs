namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// A consumer's place at a subscription in this instance, from <see cref="PersistentSubscriptionRegistry.JoinAsync"/>
/// until <see cref="PersistentSubscriptionRegistry.Leave"/>. The first seat's holder starts the subscription
/// and tells the others through <see cref="Started"/> or <see cref="Failed"/>; every holder reads
/// the running subscription from <see cref="Host"/>.
/// </summary>
internal sealed class PersistentSubscriptionSeat
{
    internal PersistentSubscriptionSeat(PersistentSubscriptionRegistry.Entry entry, bool first)
    {
        Entry = entry;
        First = first;
    }

    /// <summary>Gets a value indicating whether this seat's holder is to start the subscription.</summary>
    public bool First { get; }

    /// <summary>Gets the running subscription, once the first seat's holder has started it; faulted with the cause when it could not.</summary>
    public Task<PersistentSubscriptionHost> Host => Entry.Ready.Task;

    internal PersistentSubscriptionRegistry.Entry Entry { get; }

    /// <summary>The subscription runs.</summary>
    /// <param name="host">The running subscription.</param>
    public void Started(PersistentSubscriptionHost host) => Entry.Ready.TrySetResult(host);

    /// <summary>The subscription could not be started; every seat's holder gets the cause.</summary>
    /// <param name="cause">Why not.</param>
    public void Failed(Exception cause) => Entry.Ready.TrySetException(cause);
}
