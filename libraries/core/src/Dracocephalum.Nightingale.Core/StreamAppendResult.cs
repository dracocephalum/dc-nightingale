namespace Dracocephalum.Nightingale;

/// <summary>
/// What one stream's part of an append to several streams wrote: the revision and sequence of its
/// last event. The next append to the stream expects <see cref="Revision"/>.
/// </summary>
/// <param name="Stream">The stream written: the stream itself, or for a metadata set its metadata stream.</param>
/// <param name="Revision">Zero-based revision of the last event written to it.</param>
/// <param name="Sequence">The sequence of the last event written to it: its number in its store partition's sequence.</param>
public sealed record StreamAppendResult(string Stream, long Revision, long Sequence);
