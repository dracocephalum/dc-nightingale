using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// What a call asks of the stream it names, answered by the <see cref="StreamDescriptor"/> and
/// refused as the contract's errors: both services ask here, so a name is judged once and alike.
/// </summary>
internal static class StreamRequests
{
    /// <summary>Describes the stream a request names, and refuses what the call needs of it and it does not take.</summary>
    /// <param name="name">The stream name as the request gives it.</param>
    /// <param name="operations">What the call needs the stream to take.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="InvalidStreamNameException">The name is no stream's.</exception>
    /// <exception cref="StreamOperationNotSupportedException">The stream does not take an operation.</exception>
    public static StreamDescriptor DescribeStream(string name, params ReadOnlySpan<StreamOperation> operations)
    {
        var stream = StreamDescriptor.Parse(name);
        foreach (var operation in operations)
        {
            stream.Require(operation);
        }

        return stream;
    }
}
