namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// How a persistent subscription stands, as the instance asked can say: what the store holds
/// about it, how it runs, and where its stream ends.
/// </summary>
/// <param name="Summary">The subscription with what the store knows around it. Its live part is the running subscription's own where <paramref name="IsLiveFromOwner"/> says so, and else what the row last had.</param>
/// <param name="IsLiveFromOwner">Whether the live part was asked of the running subscription just now, by the instance that runs it.</param>
/// <param name="LastKnownPosition">The last position of the subscription's stream, in the kind the subscription counts in; <see langword="null"/> when the stream has none, or it was not looked up.</param>
internal sealed record PersistentSubscriptionDescription(PersistentSubscriptionSummary Summary, bool IsLiveFromOwner, StreamPosition? LastKnownPosition = null);
