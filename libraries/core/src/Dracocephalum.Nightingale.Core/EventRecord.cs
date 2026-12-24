using System.Text.Json.Nodes;

namespace Dracocephalum.Nightingale;

/// <summary>
/// An event as the store holds it. <see cref="Revision"/> is zero-based within the stream;
/// <see cref="Sequence"/> is the store's global sequence, the same number wherever the event appears;
/// <see cref="Ordinal"/> is its place within the virtual stream it was read from, present only
/// under <see cref="StreamPositionKind.Ordinal"/>.
/// </summary>
/// <param name="Id">The event's id.</param>
/// <param name="Stream">The stream it was appended to.</param>
/// <param name="Revision">Zero-based revision within the stream.</param>
/// <param name="Sequence">The event's number in its store partition's sequence, by the store's own name for it, its <c>seq_id</c>: rising and sparse.</param>
/// <param name="Type">The event type, as the client sent it.</param>
/// <param name="Created">Server clock at commit.</param>
/// <param name="Data">The JSON data, UTF-8; <c>{}</c> when the event was appended with binary data only.</param>
/// <param name="Metadata">User-supplied properties; empty when none were supplied.</param>
/// <param name="Ordinal">The event's zero-based, dense place within the virtual stream it was read from, or
/// <see langword="null"/> when the read was numbered globally.</param>
/// <param name="BinaryData">The binary data as it was appended; empty for none. <see cref="MetadataKeys.BinaryContentType"/> in the metadata says what it is.</param>
public sealed record EventRecord(
    Guid Id,
    string Stream,
    long Revision,
    long Sequence,
    string Type,
    DateTimeOffset Created,
    ReadOnlyMemory<byte> Data,
    JsonObject Metadata,
    long? Ordinal = null,
    ReadOnlyMemory<byte> BinaryData = default);
