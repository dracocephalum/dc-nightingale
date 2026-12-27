using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The gRPC face of <see cref="CredentialManager"/>: each call reads its request off the wire,
/// hands the caller and the parsed request to the manager, and writes the answer, or the
/// refusal as the status the contract promises, back.
/// </summary>
/// <param name="manager">The credentials, for any transport.</param>
internal sealed class CredentialsService(CredentialManager manager) : Credentials.CredentialsBase
{
    /// <inheritdoc/>
    public override async Task<CredentialResponse> Create(CreateCredentialRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var tenant = ParseTenant(request.Tenant, allowGlobal: true);
        var credential = new NewCredential(request.Name, request.Password, request.Role.ToCredentialRole() ?? CredentialRole.User, tenant);
        return new CredentialResponse
        {
            Credential = ToInfo(await manager.CreateAsync(credential, context.CancellationToken).ConfigureAwait(false)),
        };
    }

    /// <inheritdoc/>
    public override async Task<CredentialResponse> Update(UpdateCredentialRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        TenantBinding? binding = request.Tenant.Length == 0
            ? null
            : request.Tenant == "-" ? TenantBinding.Global : new TenantBinding(ParseTenant(request.Tenant, allowGlobal: false));
        var changes = new CredentialChanges(request.Role.ToCredentialRole(), binding, request.HasDisabled ? request.Disabled : null);
        return new CredentialResponse
        {
            Credential = ToInfo(await manager.UpdateAsync(request.Name, changes, context.CancellationToken).ConfigureAwait(false)),
        };
    }

    /// <inheritdoc/>
    public override async Task<CredentialResponse> SetPassword(SetPasswordRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return new CredentialResponse
        {
            Credential = ToInfo(await manager.SetPasswordAsync(request.Name, request.Password, context.CancellationToken).ConfigureAwait(false)),
        };
    }

    /// <inheritdoc/>
    public override async Task<DeleteCredentialResponse> Delete(DeleteCredentialRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        await manager.DeleteAsync(request.Name, context.CancellationToken).ConfigureAwait(false);
        return new DeleteCredentialResponse();
    }

    /// <inheritdoc/>
    public override async Task<ListCredentialsResponse> List(ListCredentialsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var response = new ListCredentialsResponse();
        response.Credentials.AddRange((await manager.ListAsync(context.CancellationToken).ConfigureAwait(false)).Select(ToInfo));
        return response;
    }

    /// <inheritdoc/>
    public override async Task<ChangeOwnPasswordResponse> ChangeOwnPassword(ChangeOwnPasswordRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        await manager.ChangeOwnPasswordAsync(request.CurrentPassword, request.NewPassword, context.CancellationToken).ConfigureAwait(false);
        return new ChangeOwnPasswordResponse();
    }

    private static Protocols.Grpc.V1.CredentialInfo ToInfo(Credential row)
    {
        var info = new Protocols.Grpc.V1.CredentialInfo
        {
            Name = row.Name,
            Role = row.Role.ToWire(),
            Tenant = row.TenantId?.ToString("D") ?? string.Empty,
            Disabled = row.IsDisabled,
            CreatedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(row.CreatedAt),
            PasswordChangedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(row.PasswordChangedAt),
        };
        if (row.LockedUntil is { } until)
        {
            info.LockedUntil = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(until);
        }

        return info;
    }

    private static Guid? ParseTenant(string tenant, bool allowGlobal)
    {
        if (tenant.Length == 0)
        {
            return allowGlobal ? null : throw NightingaleErrors.InvalidArgument("A tenant id is a UUID in its canonical form.");
        }

        return Guid.TryParseExact(tenant, "D", out var id) ? id : throw NightingaleErrors.InvalidArgument("A tenant id is a UUID in its canonical form.");
    }
}
