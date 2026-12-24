namespace Dracocephalum.Nightingale;

/// <summary>
/// The reserved stream names. A name that starts with <c>$</c> is never a plain stream: it is
/// <c>$all</c>, every event in position order; a virtual stream over a category, an event type or
/// a correlation, over the data events or the metadata events, or over the first event of every
/// stream or of a category's; or a stream's metadata stream, <c>$$</c> and the stream's name.
/// </summary>
public static class StreamNames
{
    /// <summary>Every event, in position order.</summary>
    public const string All = "$all";

    /// <summary>The prefix of a category stream: <c>$ce-orders</c> holds every event of every <c>orders-*</c> stream.</summary>
    public const string CategoryPrefix = "$ce-";

    /// <summary>The prefix of an event-type stream: <c>$et-OrderPlaced</c> holds every event of that type.</summary>
    public const string EventTypePrefix = "$et-";

    /// <summary>
    /// The data events: every event of <c>$all</c> whose type does not begin with <c>$</c>, the
    /// reference's system events, which are the events its filter that excludes them leaves.
    /// </summary>
    public const string DataEvents = "$de";

    /// <summary>
    /// The metadata events: every event of type <see cref="MetadataEventType"/>, the event-type
    /// stream <c>$et-$metadata</c> under a shorter name.
    /// </summary>
    public const string MetadataEvents = "$mde";

    /// <summary>The prefix of a correlation stream: <c>$bc-checkout-1</c> holds every event whose <c>$correlationId</c> is <c>checkout-1</c>.</summary>
    public const string CorrelationPrefix = "$bc-";

    /// <summary>The first event of every stream, one event a stream, in the order the streams began.</summary>
    public const string Streams = "$streams";

    /// <summary>The prefix of a category's streams: <c>$category-orders</c> holds the first event of every stream in category <c>orders</c>.</summary>
    public const string CategoryStreamsPrefix = "$category-";

    /// <summary>The prefix of a stream's metadata stream: <c>$$orders-1</c> holds the metadata of <c>orders-1</c>.</summary>
    public const string MetadataPrefix = "$$";

    /// <summary>The type of every event of a metadata stream.</summary>
    public const string MetadataEventType = "$metadata";

    /// <summary>The virtual streams named by a prefix and a key; no prefix is the beginning of another.</summary>
    private static readonly (string Prefix, VirtualStreamKind Kind)[] KeyedPrefixes =
    [
        (CategoryPrefix, VirtualStreamKind.Category),
        (EventTypePrefix, VirtualStreamKind.EventType),
        (CorrelationPrefix, VirtualStreamKind.Correlation),
        (CategoryStreamsPrefix, VirtualStreamKind.CategoryStreams),
    ];

    /// <summary>Whether a name is reserved rather than a plain stream's.</summary>
    /// <param name="stream">The stream name.</param>
    /// <returns>True when the name starts with <c>$</c>.</returns>
    public static bool IsReserved(string stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return stream.Length > 0 && stream[0] == '$';
    }

    /// <summary>Whether an event type is a system one: one that begins with <c>$</c>, as the reference's filter of system events has it.</summary>
    /// <param name="type">The event type.</param>
    /// <returns>True when the type starts with <c>$</c>.</returns>
    public static bool IsSystemEventType(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.Length > 0 && type[0] == '$';
    }

    /// <summary>
    /// The category of a stream: its name up to the first hyphen, when a hyphen follows at least
    /// one character, and otherwise the whole name, so a category is never empty and every stream
    /// has one: <c>orders-1</c> is in <c>orders</c>, and <c>orders</c> and <c>-1</c> are each their
    /// own. The rule the store's persisted category column computes, so what is matched in process
    /// is what a read by category matches.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <returns>The category.</returns>
    public static string CategoryOf(string stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var hyphen = stream.IndexOf('-', StringComparison.Ordinal);
        return hyphen > 0 ? stream[..hyphen] : stream;
    }

    /// <summary>The metadata stream of a plain stream: <c>$$</c> and its name.</summary>
    /// <param name="stream">The plain stream's name.</param>
    /// <returns>The metadata stream's name.</returns>
    /// <exception cref="ArgumentException">The name is empty or reserved: only a plain stream has metadata.</exception>
    public static string ToMetadataStream(string stream)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        if (IsReserved(stream))
        {
            throw new ArgumentException($"'{stream}' is reserved; only a plain stream has metadata.", nameof(stream));
        }

        return MetadataPrefix + stream;
    }

    /// <summary>Recognises a metadata stream's name: <c>$$</c> followed by a plain stream's name.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="original">The plain stream whose metadata it holds, when the name is one.</param>
    /// <returns>True for <c>$$</c> followed by a name that does not itself start with <c>$</c>.</returns>
    public static bool TryParseMetadataStream(string stream, out string original)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.Length > MetadataPrefix.Length && stream.StartsWith(MetadataPrefix, StringComparison.Ordinal) && stream[MetadataPrefix.Length] != '$')
        {
            original = stream[MetadataPrefix.Length..];
            return true;
        }

        original = string.Empty;
        return false;
    }

    /// <summary>
    /// The kind of position a stream is read in where the caller states none: revisions for a
    /// plain stream, sequence positions for <c>$all</c> and for a virtual stream, which is read
    /// in ordinals only where they are asked for.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <returns><see cref="StreamPositionKind.Revision"/> or <see cref="StreamPositionKind.Sequence"/>.</returns>
    public static StreamPositionKind GetPositionKind(string stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return stream == All || TryParseVirtual(stream, out _) ? StreamPositionKind.Sequence : StreamPositionKind.Revision;
    }

    /// <summary>
    /// The kind of position a stream is read in, given the kind a caller stated: the stream's own
    /// where none was stated or its own was, and ordinals for a virtual stream where they were
    /// asked for.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="stated">The kind the caller stated, or <see cref="StreamPositionKind.Any"/>.</param>
    /// <returns>The kind the read is in; never <see cref="StreamPositionKind.Any"/>.</returns>
    /// <exception cref="ArgumentException">The stream is not read in the stated kind.</exception>
    public static StreamPositionKind ResolvePositionKind(string stream, StreamPositionKind stated)
    {
        var own = GetPositionKind(stream);
        if (stated == StreamPositionKind.Any || stated == own)
        {
            return own;
        }

        return stated == StreamPositionKind.Ordinal && TryParseVirtual(stream, out _)
            ? StreamPositionKind.Ordinal
            : throw new ArgumentException($"The stream '{stream}' is read in {Describe(own)}, not in {Describe(stated)}.", nameof(stated));
    }

    /// <summary>
    /// A position as the stream reads it: of the stream's kind where it stated none, and itself
    /// where it stated a kind the stream is read in.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="position">The position a caller gave.</param>
    /// <returns>The position, of a stated kind.</returns>
    /// <exception cref="ArgumentException">The stream is not read in the kind the position states.</exception>
    public static StreamPosition ResolvePosition(string stream, StreamPosition position) =>
        position.ToKind(ResolvePositionKind(stream, position.Kind));

    private static string Describe(StreamPositionKind kind) => kind switch
    {
        StreamPositionKind.Revision => "revisions",
        StreamPositionKind.Sequence => "sequence positions",
        _ => "ordinals",
    };

    /// <summary>
    /// Recognises a virtual stream name: <c>$ce-</c>, <c>$et-</c>, <c>$bc-</c> or
    /// <c>$category-</c> followed by a key, <see cref="DataEvents"/>, <see cref="Streams"/>, or
    /// <see cref="MetadataEvents"/>, which is read as the event-type stream of
    /// <see cref="MetadataEventType"/>.
    /// </summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="virtualStream">The virtual stream, when the name is one.</param>
    /// <returns>True for a virtual stream's name.</returns>
    public static bool TryParseVirtual(string stream, out VirtualStreamName virtualStream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        foreach (var (prefix, kind) in KeyedPrefixes)
        {
            if (stream.Length > prefix.Length && stream.StartsWith(prefix, StringComparison.Ordinal))
            {
                virtualStream = new VirtualStreamName(kind, stream[prefix.Length..]);
                return true;
            }
        }

        if (stream == DataEvents)
        {
            virtualStream = new VirtualStreamName(VirtualStreamKind.DataEvents, string.Empty);
            return true;
        }

        if (stream == Streams)
        {
            virtualStream = new VirtualStreamName(VirtualStreamKind.Streams, string.Empty);
            return true;
        }

        if (stream == MetadataEvents)
        {
            virtualStream = new VirtualStreamName(VirtualStreamKind.EventType, MetadataEventType);
            return true;
        }

        virtualStream = default;
        return false;
    }
}
