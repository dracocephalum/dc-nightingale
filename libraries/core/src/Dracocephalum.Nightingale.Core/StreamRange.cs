namespace Dracocephalum.Nightingale;

/// <summary>
/// What a stream holds as it is read: the position reading it begins at and the position it ends
/// at, of one kind. Every read reports it before any event, which is what lets a consumer measure
/// how far behind it is. Neither is promised to be an event: a stream whose metadata hides every
/// event begins beyond its end, and <c>$all</c> begins at 0 and ends at the sequence head.
/// </summary>
public sealed record StreamRange
{
    /// <summary>Initializes a new instance of the <see cref="StreamRange"/> class.</summary>
    /// <param name="first">Where reading the stream begins: the first revision still held, greater than zero after compaction; a position for a virtual stream.</param>
    /// <param name="last">Where the stream ends: the last revision written, or the last position.</param>
    /// <exception cref="ArgumentException">The two are of different kinds, of no stated kind, or one is an end.</exception>
    public StreamRange(StreamPosition first, StreamPosition last)
    {
        if (first.Kind != last.Kind || first.Kind == StreamPositionKind.Any)
        {
            throw new ArgumentException($"A stream's range is two positions of one stated kind; {first} and {last} are not.");
        }

        if (first.IsEnd || last.IsEnd)
        {
            throw new ArgumentException("A stream's range is two numbers; an end is not one.");
        }

        First = first;
        Last = last;
    }

    /// <summary>Gets where reading the stream begins.</summary>
    public StreamPosition First { get; }

    /// <summary>Gets where the stream ends.</summary>
    public StreamPosition Last { get; }

    /// <summary>Gets the kind both positions are of.</summary>
    public StreamPositionKind Kind => First.Kind;

    /// <summary>A range from two numbers of one kind.</summary>
    /// <param name="kind">The kind; not <see cref="StreamPositionKind.Any"/>.</param>
    /// <param name="first">Where reading the stream begins.</param>
    /// <param name="last">Where the stream ends.</param>
    /// <returns>The range.</returns>
    public static StreamRange From(StreamPositionKind kind, long first, long last) =>
        new(StreamPosition.From(first).ToKind(kind), StreamPosition.From(last).ToKind(kind));

    /// <inheritdoc/>
    public override string ToString() => $"{Kind} {First.Value} to {Last.Value}";
}
