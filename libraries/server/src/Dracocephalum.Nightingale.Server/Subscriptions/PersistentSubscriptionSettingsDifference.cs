namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// Compares the settings a caller asks a persistent subscription to be created with against those
/// of the subscription that is there already, for a create that is no error where they are the
/// same.
/// </summary>
internal static class PersistentSubscriptionSettingsDifference
{
    /// <summary>
    /// Finds the settings that differ. The kind of the start is compared as
    /// <see cref="StreamPosition.Matches"/> compares: a start of no stated kind matches a
    /// subscription of any kind, since what the subscription hands back is of its own kind, and a
    /// stated kind has to be the subscription's. A start at the end is an end against an end, never
    /// the number the end was when the subscription was made. The two timeouts are compared to
    /// the millisecond, which is what is kept. Everything else is compared exactly.
    /// </summary>
    /// <param name="asked">The settings the caller asked for, its start as it stated it.</param>
    /// <param name="existing">The settings of the subscription that is there.</param>
    /// <returns>The names of the settings that differ, as <see cref="PersistentSubscriptionSettings"/> names them; none when the two are the same.</returns>
    public static IReadOnlyList<string> Find(PersistentSubscriptionSettings asked, PersistentSubscriptionSettings existing)
    {
        var differing = new List<string>();
        Add(differing, nameof(PersistentSubscriptionSettings.Start), asked.Start.Matches(existing.Start));
        Add(differing, nameof(PersistentSubscriptionSettings.MessageTimeout), ToMilliseconds(asked.MessageTimeout) == ToMilliseconds(existing.MessageTimeout));
        Add(differing, nameof(PersistentSubscriptionSettings.MaxRetryCount), asked.MaxRetryCount == existing.MaxRetryCount);
        Add(differing, nameof(PersistentSubscriptionSettings.CheckpointUpperBound), asked.CheckpointUpperBound == existing.CheckpointUpperBound);
        Add(differing, nameof(PersistentSubscriptionSettings.CheckpointAfter), ToMilliseconds(asked.CheckpointAfter) == ToMilliseconds(existing.CheckpointAfter));
        Add(differing, nameof(PersistentSubscriptionSettings.CheckpointLowerBound), asked.CheckpointLowerBound == existing.CheckpointLowerBound);
        Add(differing, nameof(PersistentSubscriptionSettings.BufferSize), asked.BufferSize == existing.BufferSize);
        Add(differing, nameof(PersistentSubscriptionSettings.MaxSubscriberCount), asked.MaxSubscriberCount == existing.MaxSubscriberCount);
        Add(differing, nameof(PersistentSubscriptionSettings.ConsumerStrategy), asked.ConsumerStrategy == existing.ConsumerStrategy);
        Add(differing, nameof(PersistentSubscriptionSettings.Filter), IsSameFilter(asked.Filter, existing.Filter));
        return differing;
    }

    private static void Add(List<string> differing, string setting, bool same)
    {
        if (!same)
        {
            differing.Add(setting);
        }
    }

    private static long ToMilliseconds(TimeSpan time) => (long)time.TotalMilliseconds;

    private static bool IsSameFilter(EventFilter? asked, EventFilter? existing) =>
        asked is null || existing is null
            ? asked is null && existing is null
            : asked.Target == existing.Target
                && string.Equals(asked.Regex, existing.Regex, StringComparison.Ordinal)
                && asked.Prefixes.SequenceEqual(existing.Prefixes, StringComparer.Ordinal)
                && asked.Exact.SequenceEqual(existing.Exact, StringComparer.Ordinal);
}
