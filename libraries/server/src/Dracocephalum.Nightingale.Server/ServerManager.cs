using System.Reflection;

using Dracocephalum.Nightingale.Server.Auth;

namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// What a server says of itself, to every protocol alike. It is asked before a caller signs in,
/// so nothing here is authorized and nothing a tenant owns is told.
/// </summary>
/// <param name="options">The host's options, for whether calls are authenticated; none in a host that registered none.</param>
/// <param name="stores">The backend's stores, for what the store was initialized with.</param>
internal sealed class ServerManager(NightingaleOptionsBase? options, ITenantStores stores)
{
    private static readonly string Version =
        typeof(ServerManager).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    /// <summary>Describes the server as it stands: the sequencer's state is the one of this moment.</summary>
    public ServerDescription Describe()
    {
        var ordinals = stores.GetStreams(TenantScope.Default).OrdinalsEnabled;
        return new ServerDescription(
            Version,
            options?.Auth.Enabled ?? false,
            stores.SupportsAllTenants,
            ordinals,
            ordinals ? stores.GetTail(TenantScope.Default).NumberingStopped : null);
    }
}
