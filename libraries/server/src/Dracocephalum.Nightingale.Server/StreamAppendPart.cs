namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// One part of an append to several streams, as a caller sends them in order: a stream's header,
/// one of its events, a stream's metadata, or a check of a stream that is not written. The parts
/// are taken as they arrive, so that an append too large is refused before all of it is received.
/// </summary>
internal abstract record StreamAppendPart
{
    private StreamAppendPart()
    {
    }

    /// <summary>Opens a stream's events: those that follow are appended to it, until the next part that is not an event.</summary>
    /// <param name="Name">The stream.</param>
    /// <param name="Expected">The state the stream is expected to be in.</param>
    public sealed record OfStream(string Name, StreamState Expected) : StreamAppendPart;

    /// <summary>One event of the stream the last header opened.</summary>
    /// <param name="Data">The event.</param>
    public sealed record OfEvent(EventData Data) : StreamAppendPart;

    /// <summary>A set of a stream's metadata.</summary>
    /// <param name="Stream">The stream.</param>
    /// <param name="Expected">The state the stream's metadata is expected to be in.</param>
    /// <param name="Value">The metadata.</param>
    public sealed record OfMetadata(string Stream, StreamState Expected, StreamMetadata Value) : StreamAppendPart;

    /// <summary>A check of a stream the append does not write to.</summary>
    /// <param name="Stream">The stream.</param>
    /// <param name="Expected">The state the stream is expected to be in.</param>
    public sealed record OfCheck(string Stream, StreamState Expected) : StreamAppendPart;
}
