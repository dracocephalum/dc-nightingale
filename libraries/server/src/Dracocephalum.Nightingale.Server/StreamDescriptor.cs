namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// A stream as its name says it: its shape, the kinds of position it is read in and what it
/// takes. Made once from the name a call gives, and the one place those rules are held, so that
/// every call asks the same thing of a name and is refused in the same words. What only the
/// store knows, whether it was initialized with ordinals or whether a stream exists, is not
/// here: the call asks the store.
/// </summary>
internal sealed class StreamDescriptor
{
    /// <summary>The longest stream name the store column holds.</summary>
    public const int MaxNameLength = 250;

    private StreamDescriptor(string name, StreamShape shape, VirtualStreamName virtualStream)
    {
        Name = name;
        Shape = shape;
        Virtual = virtualStream;
    }

    /// <summary>Gets the name, as it was given.</summary>
    public string Name { get; }

    /// <summary>Gets the shape: what the name is a name of.</summary>
    public StreamShape Shape { get; }

    /// <summary>Gets the virtual stream the name parses to; the default where <see cref="Shape"/> is not <see cref="StreamShape.Virtual"/>.</summary>
    public VirtualStreamName Virtual { get; }

    /// <summary>
    /// Gets the kind of position the stream is read in where a caller states none: revisions for
    /// a plain stream and for a metadata stream, sequence positions for <c>$all</c> and for a
    /// virtual stream.
    /// </summary>
    public StreamPositionKind PositionKind => Shape is StreamShape.All or StreamShape.Virtual ? StreamPositionKind.Sequence : StreamPositionKind.Revision;

    /// <summary>
    /// Describes a name: a plain stream's, a plain stream's metadata stream's, <c>$all</c> or a
    /// virtual stream's.
    /// </summary>
    /// <param name="name">The stream name.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="InvalidStreamNameException">The name is empty, longer than the store holds, or reserved and none of those.</exception>
    public static StreamDescriptor Parse(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new InvalidStreamNameException(name ?? string.Empty, "empty");
        }

        if (name.Length > MaxNameLength)
        {
            throw new InvalidStreamNameException(name, $"longer than {MaxNameLength} characters");
        }

        if (!StreamNames.IsReserved(name))
        {
            return new StreamDescriptor(name, StreamShape.Plain, default);
        }

        if (name == StreamNames.All)
        {
            return new StreamDescriptor(name, StreamShape.All, default);
        }

        if (StreamNames.TryParseVirtual(name, out var virtualStream))
        {
            return new StreamDescriptor(name, StreamShape.Virtual, virtualStream);
        }

        return StreamNames.TryParseMetadataStream(name, out _)
            ? new StreamDescriptor(name, StreamShape.Metadata, default)
            : throw new InvalidStreamNameException(name, "reserved and not $all, $ce-<category>, $et-<event type>, $bc-<correlation>, $category-<category>, $streams, $de, $mde or $$<stream>");
    }

    /// <summary>Says whether the stream takes an operation.</summary>
    /// <param name="operation">The operation.</param>
    /// <returns>True where a stream of this shape takes it.</returns>
    public bool Supports(StreamOperation operation) => operation switch
    {
        StreamOperation.Filter => Shape == StreamShape.All,
        StreamOperation.ReadByOrdinal => Shape == StreamShape.Virtual && Virtual.HasOrdinals,
        StreamOperation.PersistentSubscription => Shape != StreamShape.Metadata,
        _ => Shape == StreamShape.Plain,
    };

    /// <summary>Refuses an operation the stream does not take.</summary>
    /// <param name="operation">The operation.</param>
    /// <returns>The stream, for the call that goes on with it.</returns>
    /// <exception cref="StreamOperationNotSupportedException">A stream of this shape does not take the operation.</exception>
    /// <exception cref="InvalidStreamNameException">The operation is the stream's metadata, and the name of its metadata stream would be longer than the store holds.</exception>
    public StreamDescriptor Require(StreamOperation operation)
    {
        if (!Supports(operation))
        {
            throw new StreamOperationNotSupportedException(Name, operation);
        }

        // A stream's metadata is kept in a stream of its own, named two characters longer.
        if (operation == StreamOperation.Metadata && Name.Length + StreamNames.MetadataPrefix.Length > MaxNameLength)
        {
            throw new InvalidStreamNameException(Name, $"longer than {MaxNameLength - StreamNames.MetadataPrefix.Length} characters, so its metadata stream's name would not fit");
        }

        return this;
    }

    /// <summary>
    /// Gives the kind of position a call is in, from the kind its caller stated: the stream's own
    /// where none was stated or its own was, and ordinals where they were asked for of a stream
    /// that has them.
    /// </summary>
    /// <param name="stated">The kind the caller stated, or <see cref="StreamPositionKind.Any"/>.</param>
    /// <returns>The kind; never <see cref="StreamPositionKind.Any"/>.</returns>
    /// <exception cref="StreamOperationNotSupportedException">Ordinals were asked for of a stream that is not read by ordinal.</exception>
    /// <exception cref="ArgumentException">Another kind was stated than the stream is read in.</exception>
    public StreamPositionKind ResolvePositionKind(StreamPositionKind stated)
    {
        if (stated == StreamPositionKind.Ordinal)
        {
            Require(StreamOperation.ReadByOrdinal);
            return StreamPositionKind.Ordinal;
        }

        return stated == StreamPositionKind.Any || stated == PositionKind
            ? PositionKind
            : throw new ArgumentException($"The stream '{Name}' is read in positions of the kind {PositionKind}, not {stated}.", nameof(stated));
    }
}
