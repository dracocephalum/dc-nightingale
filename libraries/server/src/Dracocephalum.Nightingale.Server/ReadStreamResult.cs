namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// A bounded read of a stream, begun: where the stream begins and ends, known before its first
/// event is handed over, and then its events as they are read from the store, a page at a time.
/// </summary>
/// <param name="PositionKind">The kind of position the stream is read in, which the range and every event's position are of.</param>
/// <param name="Range">The stream's first and last positions as the read began; <see langword="null"/> for a stream that spans streams and has nothing in it.</param>
/// <param name="Events">The events, in the direction of the read, at most as many as were asked for. Read once.</param>
internal sealed record ReadStreamResult(StreamPositionKind PositionKind, StreamRange? Range, IAsyncEnumerable<EventRecord> Events);
