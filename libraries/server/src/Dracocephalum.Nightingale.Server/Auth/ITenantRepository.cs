using Dracocephalum.Nightingale.Server.Data;

namespace Dracocephalum.Nightingale.Server.Auth;

/// <summary>
/// The tenants table, for management: each call one read or one write, with no retry and nothing
/// done beyond the table. What making a tenant takes besides its row is
/// <see cref="TenantManager"/>'s; the directory reads the table on its own.
/// </summary>
internal interface ITenantRepository
{
    /// <summary>Finds the tenant that has a name; which names are the same is the database's collation to say.</summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row, or <see langword="null"/> when no tenant has the name.</returns>
    Task<Tenant?> FindByNameAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the store id the next tenant takes: the number after the highest in use, as invariant
    /// decimal text, so the key the store repeats on every row is a few bytes. An id that is not
    /// a number, the default tenant's, counts as none.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id.</returns>
    Task<string> GetNextStoreTenantIdAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Adds a tenant's row, enabled. Refused when another write took the name or the store id
    /// first, which the table's unique indexes tell.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="storeTenantId">The store id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row, or <see langword="null"/> when it was refused.</returns>
    Task<Tenant?> TryAddAsync(string name, string storeTenantId, CancellationToken cancellationToken);

    /// <summary>Renames a tenant, or disables or enables it.</summary>
    /// <param name="id">The tenant's id.</param>
    /// <param name="name">The new name, or <see langword="null"/> to keep it.</param>
    /// <param name="disabled">The new flag, or <see langword="null"/> to keep it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row as it now is, or <see langword="null"/> when there is no such tenant.</returns>
    /// <exception cref="TenantExistsException">The new name is taken.</exception>
    Task<Tenant?> UpdateAsync(Guid id, string? name, bool? disabled, CancellationToken cancellationToken);

    /// <summary>Lists all tenants, by name.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows.</returns>
    Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken cancellationToken);
}
