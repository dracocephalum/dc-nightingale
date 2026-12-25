using Dracocephalum.Nightingale.Server.Auth;

namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// The stores of a host that keeps one tenant: every scope resolves to the one stream store, the
/// one persistent subscription repository and the one tail registered beside it. A backend that serves many tenants
/// registers its own <see cref="ITenantStores"/> in its place.
/// </summary>
/// <param name="streams">The stream store.</param>
/// <param name="subscriptions">The subscription repository, or <see langword="null"/> in a host that keeps no persistent subscriptions.</param>
/// <param name="tail">The tail, or <see langword="null"/> in a host that follows no head.</param>
internal sealed class TenantStores(IStreamStore streams, IPersistentSubscriptionRepository? subscriptions = null, IStoreTail? tail = null) : ITenantStores
{
    /// <inheritdoc/>
    public bool SupportsAllTenants => true;

    /// <inheritdoc/>
    public IEqualityComparer<string> NameComparer => StringComparer.Ordinal;

    /// <inheritdoc/>
    public IStreamStore GetStreams(TenantScope scope) => streams;

    /// <inheritdoc/>
    public IPersistentSubscriptionRepository GetPersistentSubscriptions(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsWildcard)
        {
            throw new ArgumentException("Persistent subscriptions are per tenant; the wildcard has none.", nameof(scope));
        }

        return subscriptions ?? throw new InvalidOperationException("This host keeps no persistent subscriptions.");
    }

    /// <inheritdoc/>
    public IStoreTail GetTail(TenantScope scope) => tail ?? throw new InvalidOperationException("This host follows no head.");
}
