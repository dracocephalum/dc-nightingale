namespace Dracocephalum.Nightingale.Server.Auth;

/// <summary>
/// What a call must satisfy before it is served, decided on the principal and on nothing of any
/// transport: a role at least this high, and a tenant to work in. The tenant is the credential's
/// own, or, for a global credential, the one the call named, which a global credential must name
/// on every data call and which may be the wildcard on a read. Nothing is served to a disabled
/// tenant. The scope is what a call resolves its stores through, <see cref="ITenantStores"/>. A
/// refusal is one of the shared exceptions; each transport reads the named tenant from wherever
/// it carries it and maps the refusals to its own statuses.
/// </summary>
/// <param name="directory">The tenants; none in a host that keeps no tenants, where the store's default tenant is every call's scope.</param>
internal sealed class Authorizer(TenantDirectory? directory = null)
{
    /// <summary>Checks a call against what it asks to be allowed, and resolves the tenant it works in.</summary>
    /// <param name="principal">The caller.</param>
    /// <param name="permission">What the call asks to be allowed.</param>
    /// <param name="selection">The tenant the call named, which a permission that names none leaves unread.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tenant the call works in; for a permission that names none, the caller's own, or all of them for a caller bound to none.</returns>
    /// <exception cref="AccessDeniedException">The role is too low, the wildcard was named on a write, or the caller is bound to a tenant where the permission allows none.</exception>
    /// <exception cref="TenantNotFoundException">No tenant was named where one is needed, the one named is unknown or not the credential's own, or the caller's tenant is gone.</exception>
    /// <exception cref="TenantDisabledException">The tenant is disabled.</exception>
    public async Task<TenantScope> AuthorizeAsync(NightingalePrincipal principal, Permission permission, TenantSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(permission);
        if (permission.Access is { } access)
        {
            return await AuthorizeInTenantAsync(principal, permission.Role, access, selection, cancellationToken).ConfigureAwait(false);
        }

        // A call that names no tenant, a management call, works in the caller's own tenant or
        // across all of them by the caller's binding. A caller whose tenant is gone or disabled
        // is refused like any of its calls.
        Require(principal, permission.Role);
        var scope = principal.TenantId is { } bound ? await ResolveAsync(bound, cancellationToken).ConfigureAwait(false) : TenantScope.AllTenants;
        return permission.RefusalWhenBound is { } refusal && principal.TenantId is not null ? throw new AccessDeniedException(refusal) : scope;
    }

    /// <summary>Checks the role of a call that works in the tenant it names, and resolves that tenant: reading admits the wildcard, writing does not.</summary>
    private async Task<TenantScope> AuthorizeInTenantAsync(NightingalePrincipal principal, CredentialRole required, TenantAccess access, TenantSelection selection, CancellationToken cancellationToken)
    {
        Require(principal, required);
        TenantScope scope;
        if (principal.TenantId is { } bound)
        {
            // A tenant-bound credential works in its tenant; naming another is refused without
            // saying whether that other tenant exists.
            if (!selection.IsNone && selection.TenantId != bound)
            {
                throw new TenantNotFoundException(selection.TenantId);
            }

            scope = await ResolveAsync(bound, cancellationToken).ConfigureAwait(false);
        }
        else if (directory is null || (selection.IsNone && principal.Scheme == NightingalePrincipal.Anonymous.Scheme))
        {
            // No tenants are kept here, a test host; or authentication is off and the call names
            // no tenant, which is every caller of a host on a private network. The instance's
            // one tenant is the scope.
            scope = TenantScope.Default;
        }
        else if (selection.IsNone)
        {
            throw new TenantNotFoundException((Guid?)null);
        }
        else if (selection.IsWildcard)
        {
            if (access != TenantAccess.Read)
            {
                throw new AccessDeniedException("The wildcard tenant is for reads and subscriptions only.");
            }

            scope = TenantScope.AllTenants;
        }
        else
        {
            scope = await ResolveAsync(selection.TenantId!.Value, cancellationToken).ConfigureAwait(false);
        }

        return scope;
    }

    private static void Require(NightingalePrincipal principal, CredentialRole required)
    {
        if (!principal.IsAtLeast(required))
        {
            throw new AccessDeniedException($"The call needs the {required.ToString().ToLowerInvariant()} role.", required);
        }
    }

    private async Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (directory is null)
        {
            return TenantScope.Default;
        }

        var tenant = await directory.FindAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new TenantNotFoundException(tenantId);
        if (tenant.IsDisabled)
        {
            throw new TenantDisabledException(tenantId);
        }

        return new TenantScope(tenant.Id, tenant.StoreTenantId);
    }
}
