namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// One page of a stream read: the stream.s range as it was when the page was read, and the events of the page
/// in the reading direction. Fewer events than asked for means the read reached the end.
/// </summary>
/// <param name="StreamRange">The range of the stream the page was read from, at the time of the read.</param>
/// <param name="Events">The events of this page, possibly empty.</param>
internal sealed record StreamSlice(StreamRange StreamRange, IReadOnlyList<EventRecord> Events);
