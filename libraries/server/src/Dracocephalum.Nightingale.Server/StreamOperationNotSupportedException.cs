namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// A stream was asked for an operation a stream of its shape does not take: an append to a
/// virtual stream, a filter on a plain one. It is the name that decides, so the same call is
/// refused however often it is made; a stream that is missing or deleted is another refusal.
/// </summary>
internal sealed class StreamOperationNotSupportedException : NotSupportedException
{
    /// <summary>Initializes a new instance of the <see cref="StreamOperationNotSupportedException"/> class.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="operation">The operation it does not take.</param>
    public StreamOperationNotSupportedException(string stream, StreamOperation operation)
        : base($"The stream '{stream}' {Explain(operation)}.")
    {
        Stream = stream;
        Operation = operation;
    }

    /// <summary>Gets the stream name.</summary>
    public string Stream { get; }

    /// <summary>Gets the operation the stream does not take.</summary>
    public StreamOperation Operation { get; }

    private static string Explain(StreamOperation operation) => operation switch
    {
        StreamOperation.Append => "is not appended to: only a plain stream is",
        StreamOperation.Reset => "is not reset: only a plain stream is",
        StreamOperation.Archive => "is not archived: only a plain stream is",
        StreamOperation.Delete => "is not deleted: only a plain stream is",
        StreamOperation.Metadata => "has no metadata: only a plain stream has",
        StreamOperation.Filter => "is not read under a filter: only $all is",
        StreamOperation.ReadByOrdinal => "is not read by ordinal: only a virtual stream other than $de is",
        _ => "takes no persistent subscription: a plain stream, $all and a virtual stream do",
    };
}
