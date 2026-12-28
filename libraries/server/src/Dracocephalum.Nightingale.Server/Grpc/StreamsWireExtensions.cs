using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>What the <c>Streams</c> service says of a read request and writes to a read's response more than once.</summary>
internal static class StreamsWireExtensions
{
    /// <summary>Writes an event to a read's response.</summary>
    /// <param name="responseStream">The response.</param>
    /// <param name="record">The event.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the event is written.</returns>
    public static Task WriteEventAsync(this IServerStreamWriter<ReadResponse> responseStream, EventRecord record, CancellationToken cancellationToken) =>
        responseStream.WriteAsync(new ReadResponse { Event = record.ToRecordedEvent() }, cancellationToken);
}
