namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// The subscriptions this instance is serving right now, the consumers each has here, and the id the
/// instance leases them under. A subscription has one running copy per instance, shared by its
/// consumers there: the first to join starts it, under the subscription's lease, and the last to leave
/// stops it, so the subscription's limit on consumers holds within the instance and the lease holds
/// one instance per subscription across them. Once the subscription runs it can be woken, so a replay asked
/// for while consumers are connected reaches one at once instead of at the next connection;
/// asked how it stands, for whoever asks this instance about the subscription; and stopped, for a
/// change of settings its consumers have to connect again under.
/// </summary>
internal sealed class PersistentSubscriptionRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _subscriptions = new(StringComparer.Ordinal);

    /// <summary>Gets the id this instance leases subscriptions under, unique per process.</summary>
    public string InstanceId { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The lease name of a subscription.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <returns>The name.</returns>
    public static string GetLeaseName(Guid subscriptionId) => "persistent-subscription:" + subscriptionId.ToString("N");

    /// <summary>Wakes a subscription running here, so it looks at its outbox.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <returns>True when a running subscription was woken; false when none runs here.</returns>
    public bool Wake(Guid subscriptionId)
    {
        if (FindRunning(subscriptionId) is not { } host)
        {
            return false;
        }

        host.Runtime.Wake();
        return true;
    }

    /// <summary>Asks a subscription running here how it stands.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <returns>What it says, or <see langword="null"/> when none runs here.</returns>
    public PersistentSubscriptionLive? Describe(Guid subscriptionId) => FindRunning(subscriptionId)?.Runtime.Describe();

    /// <summary>Ends the calls of every consumer of a subscription running here, with the cause: the subscription was updated.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="cause">What each consumer's call ends with.</param>
    /// <returns>True when a running subscription was told; false when none runs here.</returns>
    public bool Stop(Guid subscriptionId, Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        if (FindRunning(subscriptionId) is not { } host)
        {
            return false;
        }

        host.Runtime.Fail(cause);
        return true;
    }

    /// <summary>Ends the calls of every consumer of every subscription of a tenant running here, with the cause: the tenant was disabled.</summary>
    /// <param name="tenantId">The id the store keeps for the tenant.</param>
    /// <param name="cause">What each consumer's call ends with.</param>
    public void StopTenant(string tenantId, Exception cause)
    {
        ArgumentException.ThrowIfNullOrEmpty(tenantId);
        ArgumentNullException.ThrowIfNull(cause);
        List<PersistentSubscriptionHost> hosts;
        lock (_gate)
        {
            hosts = _subscriptions.Values
                .Where(entry => !entry.Closing && entry.Ready.Task.IsCompletedSuccessfully)
                .Select(entry => entry.Ready.Task.Result)
                .Where(host => string.Equals(host.Definition.TenantId, tenantId, StringComparison.Ordinal))
                .ToList();
        }

        foreach (var host in hosts)
        {
            host.Runtime.Fail(cause);
        }
    }

    /// <summary>
    /// Seats a consumer at a subscription in this instance. The first seat starts the subscription: its holder
    /// sets <see cref="PersistentSubscriptionSeat.Host"/> once it runs, or fails it, and the others
    /// wait on that. A subscription being stopped by its last consumer is waited for, so the next
    /// consumer starts it afresh rather than joining what is going down.
    /// </summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <param name="limit">How many consumers the subscription allows here at once; 0 for no limit.</param>
    /// <param name="cancellationToken">A token to cancel the wait.</param>
    /// <returns>The seat, or <see langword="null"/> when the subscription is full.</returns>
    internal async Task<PersistentSubscriptionSeat?> JoinAsync(Guid subscriptionId, int limit, CancellationToken cancellationToken)
    {
        var name = GetLeaseName(subscriptionId);
        while (true)
        {
            Task closed;
            lock (_gate)
            {
                if (!_subscriptions.TryGetValue(name, out var entry))
                {
                    entry = new Entry();
                    _subscriptions[name] = entry;
                    entry.Count = 1;
                    return new PersistentSubscriptionSeat(entry, true);
                }

                if (!entry.Closing)
                {
                    if (limit > 0 && entry.Count >= limit)
                    {
                        return null;
                    }

                    entry.Count++;
                    return new PersistentSubscriptionSeat(entry, false);
                }

                closed = entry.Closed.Task;
            }

            await closed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gives a seat back. The last seat's holder stops the subscription, and says so with
    /// <see cref="Closed"/> once it has; until then nobody joins the subscription here.
    /// </summary>
    /// <param name="seat">The seat.</param>
    /// <returns>True when it was the last seat and the subscription is the holder's to stop.</returns>
    internal bool Leave(PersistentSubscriptionSeat seat)
    {
        lock (_gate)
        {
            seat.Entry.Count--;
            if (seat.Entry.Count > 0)
            {
                return false;
            }

            seat.Entry.Closing = true;
            return true;
        }
    }

    /// <summary>The subscription the seat's holder was the last to leave has stopped; the next consumer starts it afresh.</summary>
    /// <param name="seat">The seat.</param>
    internal void Closed(PersistentSubscriptionSeat seat)
    {
        lock (_gate)
        {
            var key = _subscriptions.FirstOrDefault(pair => pair.Value == seat.Entry).Key;
            if (key is not null)
            {
                _subscriptions.Remove(key);
            }
        }

        seat.Entry.Closed.TrySetResult();
    }

    private PersistentSubscriptionHost? FindRunning(Guid subscriptionId)
    {
        lock (_gate)
        {
            return _subscriptions.TryGetValue(GetLeaseName(subscriptionId), out var entry) && !entry.Closing && entry.Ready.Task.IsCompletedSuccessfully
                ? entry.Ready.Task.Result
                : null;
        }
    }

    /// <summary>A subscription in this instance: how many consumers are seated and the running subscription, once the first has started it.</summary>
    internal sealed class Entry
    {
        public int Count { get; set; }

        public bool Closing { get; set; }

        public TaskCompletionSource<PersistentSubscriptionHost> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
