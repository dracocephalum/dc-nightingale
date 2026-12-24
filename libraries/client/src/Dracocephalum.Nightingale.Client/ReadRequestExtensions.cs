using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;

namespace Dracocephalum.Nightingale.Client;

/// <summary>What the client writes into a read request.</summary>
internal static class ReadRequestExtensions
{
    /// <summary>Sets where the read starts, the end, the start, or a position, and the kind it states.</summary>
    public static void SetFrom(this ReadRequest request, StreamPosition from)
    {
        request.StreamPositionKind = from.Kind.ToWire();
        if (from.IsEnd)
        {
            request.End = new Google.Protobuf.WellKnownTypes.Empty();
        }
        else if (from.IsStart)
        {
            request.Start = new Google.Protobuf.WellKnownTypes.Empty();
        }
        else
        {
            request.Position = from.Value;
        }
    }
}
