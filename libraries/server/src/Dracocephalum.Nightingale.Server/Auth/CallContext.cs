namespace Dracocephalum.Nightingale.Server.Auth;

/// <summary>
/// One call, as whatever serves it sees it: who it is from, the tenant it named, where it came
/// from, and whether it is allowed what it asks. There is one for each call, made with the call's
/// scope; the transport opens it before the call is served, and what serves the call takes it in
/// its constructor and reads it when it is called, never before. A member is added here when
/// something of a call is needed, by name.
/// </summary>
/// <param name="authorizer">Decides what a caller is allowed.</param>
internal sealed class CallContext(Authorizer authorizer)
{
    private NightingalePrincipal? _principal;

    /// <summary>Gets who the call is from.</summary>
    /// <exception cref="InvalidOperationException">The call's transport did not open the context.</exception>
    public NightingalePrincipal Principal =>
        _principal ?? throw new InvalidOperationException("The call's context is not open: its transport opens it before the call is served.");

    /// <summary>Gets the tenant the call named.</summary>
    public TenantSelection Tenant { get; private set; }

    /// <summary>Gets where the call came from, as its transport says it, or <see langword="null"/> when it does not.</summary>
    public string? Peer { get; private set; }

    /// <summary>Opens the context for a call. The transport's, once for each call.</summary>
    /// <param name="principal">Who the call is from.</param>
    /// <param name="tenant">The tenant the call named.</param>
    /// <param name="peer">Where the call came from, or <see langword="null"/>.</param>
    /// <exception cref="InvalidOperationException">The context is open already.</exception>
    public void Open(NightingalePrincipal principal, TenantSelection tenant, string? peer = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (_principal is not null)
        {
            throw new InvalidOperationException("The call's context is open already.");
        }

        _principal = principal;
        Tenant = tenant;
        Peer = peer;
    }

    /// <summary>Authorizes the call for what it asks, and gives the tenant it works in.</summary>
    /// <param name="permission">What the call asks to be allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tenant the call works in: the one it named or the caller's own, or all of them for a caller bound to none where the permission names no tenant.</returns>
    /// <exception cref="AccessDeniedException">The caller's role is too low, the wildcard was named on a write, or the caller is bound to a tenant where the permission allows none.</exception>
    /// <exception cref="TenantNotFoundException">No tenant was named where one is needed, or the one named is unknown or not the caller's own.</exception>
    /// <exception cref="TenantDisabledException">The tenant is disabled.</exception>
    /// <exception cref="InvalidOperationException">The call's transport did not open the context.</exception>
    public Task<TenantScope> AuthorizeAsync(Permission permission, CancellationToken cancellationToken) =>
        authorizer.AuthorizeAsync(Principal, permission, Tenant, cancellationToken);

    /// <summary>
    /// Says whether the call would be authorized for something it does not ask: what a caller is
    /// told it may do, as <see cref="AuthorizeAsync"/> would decide it and by no second rule.
    /// </summary>
    /// <param name="permission">What a later call would ask to be allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when it would be; <see langword="false"/> when access would be denied.</returns>
    /// <exception cref="TenantNotFoundException">No tenant was named where one is needed, or the one named is unknown or not the caller's own.</exception>
    /// <exception cref="TenantDisabledException">The tenant is disabled.</exception>
    public async Task<bool> IsAuthorizedAsync(Permission permission, CancellationToken cancellationToken)
    {
        try
        {
            await AuthorizeAsync(permission, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (AccessDeniedException)
        {
            return false;
        }
    }
}
