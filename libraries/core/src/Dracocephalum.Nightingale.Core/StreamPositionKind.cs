namespace Dracocephalum.Nightingale;

/// <summary>
/// Which numbers a <see cref="StreamPosition"/> counts in. A stream is read in one kind: a plain
/// stream in revisions, <c>$all</c> in sequence positions, and a virtual stream in sequence
/// positions or, where asked for, in ordinals.
/// </summary>
public enum StreamPositionKind
{
    /// <summary>
    /// Not stated: the call that takes the position gives it the kind its stream has. What a
    /// position typed by hand is, and never what the library hands back.
    /// </summary>
    Any = 0,

    /// <summary>An event's place in its own stream, dense from 0.</summary>
    Revision = 1,

    /// <summary>An event's number in its store partition's sequence: rising and sparse.</summary>
    Sequence = 2,

    /// <summary>
    /// An event's dense number within a virtual stream, from 0, on a store initialized with
    /// ordinals; asked for by stating it.
    /// </summary>
    Ordinal = 3,
}
