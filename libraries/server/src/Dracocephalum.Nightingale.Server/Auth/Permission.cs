namespace Dracocephalum.Nightingale.Server.Auth;

/// <summary>
/// What a call is asked to be allowed, one of the five there are: the role it takes, and what of
/// a tenant it touches. Every operation names one of these and nothing else, so who may do what
/// is read here and nowhere beside it.
/// </summary>
internal sealed record Permission
{
    private Permission(CredentialRole role, TenantAccess? access, string? refusalWhenBound = null)
    {
        Role = role;
        Access = access;
        RefusalWhenBound = refusalWhenBound;
    }

    /// <summary>Gets the permission to read and subscribe to a tenant's events, or every tenant's under the wildcard: any user.</summary>
    public static Permission ReadEvents { get; } = new(CredentialRole.User, TenantAccess.Read);

    /// <summary>Gets the permission to append to a tenant's streams, change their metadata, and consume a persistent subscription: any user.</summary>
    public static Permission WriteEvents { get; } = new(CredentialRole.User, TenantAccess.Write);

    /// <summary>Gets the permission to manage a tenant's streams and the persistent subscriptions over them, deleting among it: ops.</summary>
    public static Permission ManageStreams { get; } = new(CredentialRole.Ops, TenantAccess.Write);

    /// <summary>Gets the permission to manage credentials, a tenant's own for an admin bound to it: an admin.</summary>
    public static Permission ManageCredentials { get; } = new(CredentialRole.Admin, null);

    /// <summary>Gets the permission to manage tenants, which are above any tenant: an admin bound to none.</summary>
    public static Permission ManageTenants { get; } = new(CredentialRole.Admin, null, "Tenants are managed by a global administrator.");

    /// <summary>Gets the role the call needs at least.</summary>
    public CredentialRole Role { get; }

    /// <summary>Gets what the call does with the tenant it names, or <see langword="null"/> for a call that names none and works by the caller's own binding.</summary>
    public TenantAccess? Access { get; }

    /// <summary>Gets what a caller bound to a tenant is refused with, or <see langword="null"/> where one is allowed.</summary>
    public string? RefusalWhenBound { get; }
}
