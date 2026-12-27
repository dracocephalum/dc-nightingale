namespace Dracocephalum.Nightingale;

/// <summary>
/// What a stream supports for the caller that asked, at the moment it asked: a snapshot the
/// server gives and no promise, since a call made after it can still be refused. It says nothing
/// of whether the stream exists.
/// </summary>
/// <param name="DefaultPositionKind">The kind a position of no stated kind, a bare number among them, is taken as on this stream.</param>
/// <param name="SupportedPositionKinds">Every kind the stream can be read in, the default among them; <see cref="StreamPositionKind.Ordinal"/> beside it for a virtual stream that has ordinals on a store initialized with them.</param>
/// <param name="CanAppend">Events can be appended to the stream, and the caller may write.</param>
/// <param name="CanArchive">The stream is one that is archived, the server's deletion level allows it, and the caller's role does.</param>
/// <param name="CanDelete">The stream is one that is deleted, the server's deletion level allows it, and the caller's role does.</param>
public sealed record StreamCapabilities(
    StreamPositionKind DefaultPositionKind,
    IReadOnlyList<StreamPositionKind> SupportedPositionKinds,
    bool CanAppend,
    bool CanArchive,
    bool CanDelete);
