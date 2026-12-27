using System.Globalization;

using Dracocephalum.Nightingale.Server.Auth;
using Microsoft.EntityFrameworkCore;

namespace Dracocephalum.Nightingale.Server.Data;

/// <summary>The tenants table, through the gateway's own context, a context per call.</summary>
/// <param name="contexts">Makes a context per call.</param>
/// <param name="time">The clock.</param>
internal sealed class TenantRepository(IDbContextFactory<NightingaleDbContext> contexts, TimeProvider time) : ITenantRepository
{
    /// <inheritdoc/>
    public async Task<Tenant?> FindByNameAsync(string name, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Tenants.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<string> GetNextStoreTenantIdAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var taken = await context.Tenants.Select(row => row.StoreTenantId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var next = taken.Select(id => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).DefaultIfEmpty(0).Max() + 1;
        return next.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public async Task<Tenant?> TryAddAsync(string name, string storeTenantId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = name,
            StoreTenantId = storeTenantId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        context.Tenants.Add(tenant);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // A unique index refused the row: the name or the store id was taken by another
            // write since the caller looked.
            return null;
        }

        return tenant;
    }

    /// <inheritdoc/>
    public async Task<Tenant?> UpdateAsync(Guid id, string? name, bool? disabled, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var tenant = await context.Tenants.SingleOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return null;
        }

        if (name is not null && name != tenant.Name)
        {
            if (await context.Tenants.AnyAsync(row => row.Name == name && row.Id != id, cancellationToken).ConfigureAwait(false))
            {
                throw new TenantExistsException($"A tenant named '{name}' exists.");
            }

            tenant.Name = name;
        }

        if (disabled is { } flag)
        {
            tenant.IsDisabled = flag;
        }

        tenant.UpdatedAt = time.GetUtcNow();
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception)
        {
            throw new TenantExistsException($"A tenant named '{name}' exists.", exception);
        }

        return tenant;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Tenants.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
