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
    /// <exception cref="RpcException">The name is no stream's, or the stream does not take an operation.</exception>
    public static StreamDescriptor DescribeStream(string name, params ReadOnlySpan<StreamOperation> operations)
    {
        try
        {
            var stream = StreamDescriptor.Parse(name);
            foreach (var operation in operations)
            {
                stream.Require(operation);
            }

            return stream;
        }
        catch (Exception refusal) when (NightingaleErrors.TryTranslate(refusal, out var status))
        {
            throw status;
        }
    }

    /// <summary>Refuses an operation the stream does not take.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="operation">The operation.</param>
    /// <exception cref="RpcException">The stream does not take the operation.</exception>
    public static void RequireSupport(this StreamDescriptor stream, StreamOperation operation)
    {
        try
        {
            stream.Require(operation);
        }
        catch (Exception refusal) when (NightingaleErrors.TryTranslate(refusal, out var status))
        {
            throw status;
        }
    }

    /// <summary>Gives the kind of position a call is in, from the kind its caller stated.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="stated">The kind the caller stated, or none.</param>
    /// <returns>The kind; never <see cref="StreamPositionKind.Any"/>.</returns>
    /// <exception cref="RpcException">The stream is not read in the stated kind.</exception>
    public static StreamPositionKind ResolveKind(this StreamDescriptor stream, StreamPositionKind stated)
    {
        try
        {
            return stream.ResolvePositionKind(stated);
        }
        catch (Exception refusal) when (NightingaleErrors.TryTranslate(refusal, out var status))
        {
            throw status;
        }
    }
}
