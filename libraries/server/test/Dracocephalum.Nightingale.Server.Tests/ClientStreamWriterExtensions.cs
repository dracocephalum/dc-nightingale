using Grpc.Core;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>
/// How a test writes to a call the server is expected to refuse. The server answers a refusal as
/// soon as it has the message it refuses, which can be before the client's write has returned,
/// and a write to a call that has ended fails too, with a status and without the details. That
/// failure is left for the response to give in full, which is where the test reads it: a write
/// that fails for any other reason leaves a response that is not the refusal expected.
/// </summary>
internal static class ClientStreamWriterExtensions
{
    /// <summary>Writes a request of a call the server is expected to end, on this request or one before it.</summary>
    /// <typeparam name="TRequest">The request message.</typeparam>
    /// <param name="requests">The call's requests.</param>
    /// <param name="request">The request.</param>
    /// <returns>A task that completes when the request is written, or the call has ended.</returns>
    public static async Task WriteUnlessEndedAsync<TRequest>(this IClientStreamWriter<TRequest> requests, TRequest request)
    {
        try
        {
            await requests.WriteAsync(request, TestContext.Current.CancellationToken);
        }
        catch (RpcException)
        {
            // The response says why.
        }
    }

    /// <summary>Writes the last request of a call the server is expected to refuse, and completes the requests.</summary>
    /// <typeparam name="TRequest">The request message.</typeparam>
    /// <param name="requests">The call's requests.</param>
    /// <param name="last">The last request.</param>
    /// <returns>A task that completes when the requests are complete, or the call has ended.</returns>
    public static async Task WriteLastAsync<TRequest>(this IClientStreamWriter<TRequest> requests, TRequest last)
    {
        try
        {
            await requests.WriteAsync(last, TestContext.Current.CancellationToken);
            await requests.CompleteAsync();
        }
        catch (RpcException)
        {
            // The response says why.
        }
    }
}
