using Dracocephalum.Nightingale.Server.Data;

namespace Dracocephalum.Nightingale.Server.Auth;

/// <summary>
/// Manages tenants, for whichever transport carries the request; a global admin's call, every
/// one of them. A refusal is one of the shared exceptions; a request that is not well formed is
/// an <see cref="ArgumentException"/> that says what is wrong with it. Making a tenant is more
/// than its row: the store is readied for it first, so a row never names a tenant the store does
/// not have, and this instance knows it at once after; the other instances read it on their
/// cadence.
/// </summary>
/// <param name="tenants">The tenants table.</param>
/// <param name="provisioner">Readies the store for a new tenant.</param>
/// <param name="directory">Where a change made here is applied at once.</param>
/// <param name="call">The call the manager serves, which says who is calling and is asked whether they may.</param>
internal sealed class TenantManager(ITenantRepository tenants, ITenantProvisioner provisioner, TenantDirectory directory, CallContext call)
{
    /// <summary>
    /// How many times a create takes the next store id when another instance's create keeps
    /// taking it first.
    /// </summary>
    public const int CreateAttempts = 5;

    /// <summary>Creates a tenant.</summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row.</returns>
    /// <exception cref="TenantExistsException">The name is taken.</exception>
    /// <exception cref="InvalidOperationException">Every attempt found its store id taken by another create.</exception>
    public async Task<Tenant> CreateAsync(string name, CancellationToken cancellationToken)
    {
        var (tenant, created) = await CreateIfNotExistsAsync(name, cancellationToken).ConfigureAwait(false);
        return created ? tenant : throw new TenantExistsException($"A tenant named '{name}' exists.");
    }

    /// <summary>
    /// Creates a tenant where none has the name, and gives the one that has it where one does:
    /// what a provisioning script run more than once calls. The tenant found is given as it is,
    /// disabled or not; enabling it is <see cref="UpdateAsync"/>'s.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row, and whether this call created it.</returns>
    /// <exception cref="InvalidOperationException">Every attempt found its store id taken by another create.</exception>
    public async Task<(Tenant Tenant, bool Created)> CreateIfNotExistsAsync(string name, CancellationToken cancellationToken)
    {
        await call.AuthorizeAsync(Permission.ManageTenants, cancellationToken).ConfigureAwait(false);
        var named = RequireName(name);
        for (var attempt = 1; attempt <= CreateAttempts; attempt++)
        {
            // The name is looked for before the store is readied, and again after a refusal, when
            // it may be the name another create took.
            if (await tenants.FindByNameAsync(named, cancellationToken).ConfigureAwait(false) is { } existing)
            {
                return (existing, false);
            }

            var storeTenantId = await tenants.GetNextStoreTenantIdAsync(cancellationToken).ConfigureAwait(false);
            await provisioner.ProvisionAsync(storeTenantId, cancellationToken).ConfigureAwait(false);
            if (await tenants.TryAddAsync(named, storeTenantId, cancellationToken).ConfigureAwait(false) is { } tenant)
            {
                directory.Apply(tenant);
                return (tenant, true);
            }
        }

        throw new InvalidOperationException($"The tenant '{name}' was not made: in {CreateAttempts} attempts, another create took the store id each time.");
    }

    /// <summary>Renames a tenant, or disables or enables it.</summary>
    /// <param name="id">The tenant's id.</param>
    /// <param name="name">The new name, or <see langword="null"/> to keep it.</param>
    /// <param name="disabled">The new flag, or <see langword="null"/> to keep it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row as it now is.</returns>
    /// <exception cref="TenantNotFoundException">No such tenant.</exception>
    /// <exception cref="TenantExistsException">The new name is taken.</exception>
    public async Task<Tenant> UpdateAsync(Guid id, string? name, bool? disabled, CancellationToken cancellationToken)
    {
        await call.AuthorizeAsync(Permission.ManageTenants, cancellationToken).ConfigureAwait(false);
        var named = name is null ? null : RequireName(name);
        var tenant = await tenants.UpdateAsync(id, named, disabled, cancellationToken).ConfigureAwait(false)
            ?? throw new TenantNotFoundException(id);
        directory.Apply(tenant);
        return tenant;
    }

    /// <summary>Lists all tenants.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows, by name.</returns>
    public async Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken cancellationToken)
    {
        await call.AuthorizeAsync(Permission.ManageTenants, cancellationToken).ConfigureAwait(false);
        return await tenants.ListAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 250)
        {
            throw new ArgumentException("A tenant's name is 1 to 250 characters.");
        }

        return name;
    }
}
