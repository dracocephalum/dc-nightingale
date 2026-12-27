namespace Dracocephalum.Nightingale;

/// <summary>What a create that takes a tenant being there already for no error gives: the tenant, and which it was.</summary>
/// <param name="Tenant">The tenant of the name: the one this call created, or the one that was there, as it is.</param>
/// <param name="Created"><see langword="true"/> when this call created the tenant; <see langword="false"/> when it was there already.</param>
public sealed record TenantCreationResult(TenantInfo Tenant, bool Created);
