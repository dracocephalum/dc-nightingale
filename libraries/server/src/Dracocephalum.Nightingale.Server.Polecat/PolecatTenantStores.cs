using System.Collections.Concurrent;

using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using Dracocephalum.Nightingale.Server.Polecat.Data;
using Dracocephalum.Nightingale.Server.Sequencing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Polecat;

namespace Dracocephalum.Nightingale.Server.Polecat;

/// <summary>
/// The stores of the tenants this instance has served, over the one document store, the one
/// sequence and the gateway's one set of tables: a stream store per tenant, which opens every
/// session for that tenant, and a persistent subscription repository per tenant, which reads and writes that tenant's
/// rows. Both are made on first use and kept for the instance's life; they hold no connection
/// of their own, so keeping one per tenant costs the objects and nothing else. The wildcard scope
/// gets one stream store with no tenant, which reads <c>$all</c> and the virtual streams across
/// tenants through the mirror of the events table. Bounded reads of plain streams go through the
/// mirror over the read-only connection when the host asks for it.
/// </summary>
/// <param name="store">The document store.</param>
/// <param name="events">Makes the mirror of the store's events table over the main connection.</param>
/// <param name="ordinals">Whether the store was initialized with ordinals.</param>
/// <param name="partitionedByTenant">Whether the store is partitioned by tenant.</param>
/// <param name="readOnlyEvents">Makes the same mirror over the read-only connection, or <see langword="null"/> when the host does not read through it.</param>
/// <param name="readOnlyStreams">Makes the same mirror over the read-only connection for bounded reads of plain streams, or <see langword="null"/> when they stay on the main connection.</param>
/// <param name="contexts">Makes the gateway's own context.</param>
/// <param name="supportsAllTenants">Whether positions are coherent across tenants, which they are while the sequence is shared.</param>
/// <param name="tails">The tail of a tenant by the id the store keeps for it: the one tail of the process while the sequence is shared, the tenant's own under a sequence per tenant.</param>
/// <param name="appended">What every stream store pulses after an append commits, to wake the tail.</param>
/// <param name="names">How the database compares names, as near as the process can.</param>
/// <param name="logger">The logger the stream stores log through.</param>
internal sealed class PolecatTenantStores(
    IDocumentStore store,
    IDbContextFactory<EventsDbContext> events,
    bool ordinals,
    bool partitionedByTenant,
    IDbContextFactory<ReadOnlyEventsDbContext>? readOnlyEvents,
    IDbContextFactory<ReadOnlyEventsDbContext>? readOnlyStreams,
    IDbContextFactory<NightingaleDbContext> contexts,
    bool supportsAllTenants,
    Func<string, IStoreTail> tails,
    AppendSignal appended,
    NameComparison names,
    TimeProvider timeProvider,
    ILogger<PolecatStreamStore> logger) : ITenantStores
{
    private readonly ConcurrentDictionary<string, PolecatStreamStore> _streams = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PersistentSubscriptionRepository> _subscriptions = new(StringComparer.Ordinal);
    private readonly Lazy<PolecatStreamStore> _allTenants = new(() => new PolecatStreamStore(store, null, events, ordinals, partitionedByTenant, readOnlyEvents, readOnlyStreams, appended, timeProvider, logger));

    /// <inheritdoc/>
    public bool SupportsAllTenants => supportsAllTenants;

    /// <inheritdoc/>
    public IEqualityComparer<string> NameComparer => names.Comparer;

    /// <inheritdoc/>
    public IStreamStore GetStreams(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsWildcard)
        {
            if (!supportsAllTenants)
            {
                throw new ArgumentException("The store numbers each tenant on its own, so no read spans all tenants.", nameof(scope));
            }

            return _allTenants.Value;
        }

        return _streams.GetOrAdd(GetTenantId(scope), id => new PolecatStreamStore(store, id, events, ordinals, partitionedByTenant, readOnlyEvents, readOnlyStreams, appended, timeProvider, logger));
    }

    /// <inheritdoc/>
    public IPersistentSubscriptionRepository GetPersistentSubscriptions(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsWildcard)
        {
            throw new ArgumentException("Persistent subscriptions are per tenant; the wildcard has none.", nameof(scope));
        }

        return _subscriptions.GetOrAdd(GetTenantId(scope), id => new PersistentSubscriptionRepository(contexts, id, timeProvider));
    }

    /// <inheritdoc/>
    public IStoreTail GetTail(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsWildcard && !supportsAllTenants)
        {
            throw new ArgumentException("The store numbers each tenant on its own, so no one head spans all tenants.", nameof(scope));
        }

        // Under the wildcard the sequence is shared, and every tenant's tail is the one tail.
        return tails(GetTenantId(scope));
    }

    /// <summary>The id the store keeps for the scope's tenant; the store's default tenant for a scope that names none.</summary>
    private static string GetTenantId(TenantScope scope) => scope.StoreTenantId ?? JasperFx.StorageConstants.DefaultTenantId;
}
