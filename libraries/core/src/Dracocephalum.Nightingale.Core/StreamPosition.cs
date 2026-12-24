using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>
/// A place in a stream as it is read, with the kind of number it is: a revision, a sequence
/// position or an ordinal, or <see cref="StreamPositionKind.Any"/> where the caller did not say
/// and the stream decides. A kind's start is its position 0; its end is after its last event,
/// never an event, and is where a backwards read begins.
/// </summary>
/// <remarks>
/// Two positions are compared by a method, so that the question asked is on the page:
/// <see cref="Equals(StreamPosition)"/> for the same kind and number, <see cref="Matches"/> to let
/// an unstated kind take the other's, <see cref="IsStart"/> and <see cref="IsEnd"/> for the ends
/// of whichever kind. The <c>==</c> and <c>!=</c> operators do not compile.
/// </remarks>
public readonly struct StreamPosition : IEquatable<StreamPosition>, IComparable<StreamPosition>
{
    private const long EndValue = long.MaxValue;
    private const string UseAMethod = "Compare stream positions by a method: Equals for the same kind and number, Matches to let an unstated kind take the other's, IsStart or IsEnd for the ends of any kind.";

    private readonly long _value;

    private StreamPosition(long value, StreamPositionKind kind)
    {
        _value = value;
        Kind = kind;
    }

    /// <summary>Gets the start of a stream, of the kind the stream has.</summary>
    public static Boundary Start => default;

    /// <summary>Gets the end of a stream, after its last event, of the kind the stream has.</summary>
    public static Boundary End { get; } = new(isEnd: true);

    /// <summary>Gets the positions that are revisions: places in a plain stream.</summary>
    public static Numbering Revision { get; } = new(StreamPositionKind.Revision);

    /// <summary>Gets the positions that are sequence positions: places in <c>$all</c> or in a virtual stream.</summary>
    public static Numbering Sequence { get; } = new(StreamPositionKind.Sequence);

    /// <summary>Gets the positions that are ordinals: places in a virtual stream read by ordinal.</summary>
    public static Numbering Ordinal { get; } = new(StreamPositionKind.Ordinal);

    /// <summary>Gets the kind of number this is.</summary>
    public StreamPositionKind Kind { get; }

    /// <summary>Gets the number.</summary>
    /// <exception cref="InvalidOperationException">This is an end, which has no number: ask <see cref="IsEnd"/> first.</exception>
    public long Value => IsEnd ? throw new InvalidOperationException("The end of a stream has no number; ask IsEnd first.") : _value;

    /// <summary>Gets a value indicating whether this is its kind's start, position 0.</summary>
    public bool IsStart => _value == 0;

    /// <summary>Gets a value indicating whether this is an end, of whichever kind.</summary>
    public bool IsEnd => _value == EndValue;

    /// <summary>Compiles as an error: compare by a method.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another.</param>
    /// <returns>Nothing: it does not compile.</returns>
    [Obsolete(UseAMethod, error: true)]
    public static bool operator ==(StreamPosition left, StreamPosition right) => left.Equals(right);

    /// <summary>Compiles as an error: compare by a method.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another.</param>
    /// <returns>Nothing: it does not compile.</returns>
    [Obsolete(UseAMethod, error: true)]
    public static bool operator !=(StreamPosition left, StreamPosition right) => !left.Equals(right);

    /// <summary>Tells whether a position is before another of its kind.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another of the same kind.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool operator <(StreamPosition left, StreamPosition right) => left.CompareTo(right) < 0;

    /// <summary>Tells whether a position is before another of its kind, or the same.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another of the same kind.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool operator <=(StreamPosition left, StreamPosition right) => left.CompareTo(right) <= 0;

    /// <summary>Tells whether a position is after another of its kind.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another of the same kind.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool operator >(StreamPosition left, StreamPosition right) => left.CompareTo(right) > 0;

    /// <summary>Tells whether a position is after another of its kind, or the same.</summary>
    /// <param name="left">A position.</param>
    /// <param name="right">Another of the same kind.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool operator >=(StreamPosition left, StreamPosition right) => left.CompareTo(right) >= 0;

    /// <summary>A bare number as a position of no stated kind: the stream it is used on decides.</summary>
    /// <param name="value">The number, zero or more.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or is the one kept for an end.</exception>
    public static implicit operator StreamPosition(long value) => From(value);

    /// <summary>Creates a position of no stated kind: the stream it is used on decides.</summary>
    /// <param name="value">The number, zero or more.</param>
    /// <returns>The position.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or is the one kept for an end.</exception>
    public static StreamPosition From(long value) => Create(value, StreamPositionKind.Any);

    /// <summary>Creates a position of a kind, as a number and its kind come apart from a store or a wire.</summary>
    /// <param name="value">The number, zero or more.</param>
    /// <param name="kind">The kind; <see cref="StreamPositionKind.Any"/> leaves it to the stream the position is used on.</param>
    /// <returns>The position.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative, or is the one kept for an end.</exception>
    public static StreamPosition From(long value, StreamPositionKind kind) => Create(value, kind);

    /// <summary>
    /// The position as a kind: itself where it is of that kind already, and of that kind where it
    /// stated none. What a call does with a position it was given, once it knows its stream.
    /// </summary>
    /// <param name="kind">The kind the stream has; not <see cref="StreamPositionKind.Any"/>.</param>
    /// <returns>The position, of the kind.</returns>
    /// <exception cref="ArgumentException">The position states another kind, or <paramref name="kind"/> is <see cref="StreamPositionKind.Any"/>.</exception>
    public StreamPosition ToKind(StreamPositionKind kind)
    {
        if (kind == StreamPositionKind.Any)
        {
            throw new ArgumentException("A position is resolved to a kind a stream has, never to Any.", nameof(kind));
        }

        return Kind == kind || Kind == StreamPositionKind.Any
            ? new StreamPosition(_value, kind)
            : throw new ArgumentException($"The position {this} is {Describe(Kind)}, where {Describe(kind)} is expected.");
    }

    /// <summary>The position immediately after this one, of the same kind.</summary>
    /// <returns>The next position.</returns>
    /// <exception cref="InvalidOperationException">This is an end.</exception>
    public StreamPosition Next() =>
        IsEnd ? throw new InvalidOperationException("There is no position after the end.") : new(_value + 1, Kind);

    /// <summary>
    /// Tells whether two positions are the same place where a kind not stated takes the other's:
    /// the numbers are equal, and the kinds are equal or either is
    /// <see cref="StreamPositionKind.Any"/>. Not an equality: two positions that each match a
    /// third need not match each other.
    /// </summary>
    /// <param name="other">The other position.</param>
    /// <returns><see langword="true"/> when they match.</returns>
    public bool Matches(StreamPosition other) =>
        _value == other._value && (Kind == other.Kind || Kind == StreamPositionKind.Any || other.Kind == StreamPositionKind.Any);

    /// <summary>Tells whether two positions are of the same kind and the same number.</summary>
    /// <param name="other">The other position.</param>
    /// <returns><see langword="true"/> when they are.</returns>
    public bool Equals(StreamPosition other) => _value == other._value && Kind == other.Kind;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is StreamPosition other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_value, Kind);

    /// <summary>
    /// Orders two positions of one kind; an end is after every other position. A position of no
    /// stated kind, a bare number among them, takes the other's, as in <see cref="Matches"/>, so
    /// that a position is compared with a number as it reads: <c>checkpoint >= 42</c>.
    /// </summary>
    /// <param name="other">The other position, of the same kind or of none stated.</param>
    /// <returns>Less than zero, zero, or more than zero, as this is before, at, or after the other.</returns>
    /// <exception cref="ArgumentException">The positions state different kinds.</exception>
    public int CompareTo(StreamPosition other) =>
        Kind == other.Kind || Kind == StreamPositionKind.Any || other.Kind == StreamPositionKind.Any
            ? _value.CompareTo(other._value)
            : throw new ArgumentException($"The positions {this} and {other} are of different kinds, {Describe(Kind)} and {Describe(other.Kind)}, and have no order.", nameof(other));

    /// <inheritdoc/>
    public override string ToString()
    {
        var place = IsEnd ? "End" : _value.ToString(CultureInfo.InvariantCulture);
        return Kind == StreamPositionKind.Any ? place : $"{Kind} {place}";
    }

    private static StreamPosition Create(long value, StreamPositionKind kind) =>
        value < 0 || value == EndValue
            ? throw new ArgumentOutOfRangeException(nameof(value), value, "A stream position is zero or more, and below the number kept for an end.")
            : new(value, kind);

    private static string Describe(StreamPositionKind kind) => kind switch
    {
        StreamPositionKind.Revision => "a revision",
        StreamPositionKind.Sequence => "a sequence position",
        StreamPositionKind.Ordinal => "an ordinal",
        _ => "of no stated kind",
    };

    /// <summary>
    /// The start or the end of a stream before it has a kind: what <see cref="Start"/> and
    /// <see cref="End"/> are, and a <see cref="StreamPosition"/> of no stated kind wherever one is
    /// taken.
    /// </summary>
    public readonly struct Boundary
    {
        private readonly bool _isEnd;

        internal Boundary(bool isEnd) => _isEnd = isEnd;

        /// <summary>The boundary as a position of no stated kind.</summary>
        /// <param name="boundary">The boundary.</param>
        public static implicit operator StreamPosition(Boundary boundary) => boundary.ToStreamPosition();

        /// <summary>The boundary as a position of no stated kind.</summary>
        /// <returns>The position.</returns>
        public StreamPosition ToStreamPosition() => new(_isEnd ? EndValue : 0, StreamPositionKind.Any);

        /// <inheritdoc/>
        public override string ToString() => _isEnd ? "End" : "0";
    }

    /// <summary>
    /// The positions of one kind: what <see cref="Revision"/>, <see cref="Sequence"/> and
    /// <see cref="StreamPosition.Ordinal"/> are.
    /// </summary>
    public readonly struct Numbering
    {
        private readonly StreamPositionKind _kind;

        internal Numbering(StreamPositionKind kind) => _kind = kind;

        /// <summary>Gets the kind's start, its position 0.</summary>
        public StreamPosition Start => new(0, _kind);

        /// <summary>Gets the kind's end, after its last event.</summary>
        public StreamPosition End => new(EndValue, _kind);

        /// <summary>Creates a position of the kind.</summary>
        /// <param name="value">The number, zero or more.</param>
        /// <returns>The position.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The number is negative, or is the one kept for an end.</exception>
        public StreamPosition From(long value) => Create(value, _kind);
    }
}
