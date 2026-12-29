using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// The server-features service: liveness, the server's version, and what the store was
/// initialized with, so a client can learn before its first read whether the virtual streams can
/// be read by ordinal.
/// </summary>
internal sealed class ServerFeaturesService(ServerManager manager) : ServerFeatures.ServerFeaturesBase
{
    /// <inheritdoc/>
    public override Task<PingResponse> Ping(PingRequest request, ServerCallContext context)
    {
        var server = manager.Describe();
        return Task.FromResult(new PingResponse
        {
            Version = server.Version,
            SupportsOrdinals = server.OrdinalsEnabled,
            AuthenticationRequired = server.AuthenticationRequired,
            SupportsAllTenants = server.SupportsAllTenants,
            OrdinalSequencer = server.OrdinalsEnabled ? ToState(server.NumberingStopped) : OrdinalSequencerState.Unspecified,
        });
    }

    private static OrdinalSequencerState ToState(OrdinalSequencerException? stopped) => stopped switch
    {
        null => OrdinalSequencerState.Running,
        OrdinalSequencerDisabledException => OrdinalSequencerState.Disabled,
        _ => OrdinalSequencerState.Faulted,
    };
}
