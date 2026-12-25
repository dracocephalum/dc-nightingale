using Dracocephalum.Nightingale.Server.Auth;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The gRPC side of a call's context: the tenant the <c>nightingale-tenant</c> header names, read
/// when the interceptor opens the context, and the shared exceptions an authorization refuses
/// with turned into the statuses the contract promises.
/// </summary>
internal static class Authorization
{
    /// <summary>The header a global credential names its tenant in.</summary>
    public const string TenantHeader = "nightingale-tenant";

    /// <summary>The value of the header that spans all tenants, on a read.</summary>
    public const string Wildcard = "*";

    /// <summary>Reads the tenant a call names in its header.</summary>
    /// <param name="context">The call.</param>
    /// <returns>The tenant named: none, all of them, or one.</returns>
    /// <exception cref="RpcException">The header is neither the wildcard nor a tenant's id.</exception>
    public static TenantSelection ReadTenant(this ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var header = context.RequestHeaders.GetValue(TenantHeader)?.Trim() ?? string.Empty;
        if (header.Length == 0)
        {
            return TenantSelection.None;
        }

        if (header == Wildcard)
        {
            return TenantSelection.Wildcard;
        }

        // Named as the header did, so the client sees what it sent.
        return Guid.TryParseExact(header, "D", out var named) ? new TenantSelection(named, false) : throw NightingaleErrors.TenantNotFound(header);
    }

    /// <summary>Authorizes a call for what it asks, refusing as the contract does.</summary>
    /// <param name="call">The call's context.</param>
    /// <param name="permission">What the call asks to be allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tenant the call works in.</returns>
    /// <exception cref="RpcException">The call is not allowed, or its tenant is unknown or disabled.</exception>
    public static async Task<TenantScope> AuthorizeOrRefuseAsync(this CallContext call, Permission permission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return await call.AuthorizeAsync(permission, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (NightingaleErrors.TryTranslate(exception, out var status))
        {
            throw status;
        }
    }
}
