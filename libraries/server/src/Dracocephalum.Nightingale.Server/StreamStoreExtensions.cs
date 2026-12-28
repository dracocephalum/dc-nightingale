namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// The reads of a stream that spans streams, <c>$all</c> or a virtual stream, asked of a store by
/// the stream and the kind of position it is read in, so that a caller does not tell the three
/// apart itself. A plain stream is not among them: its page brings its range, a stream that is
/// not there is an answer of its own, and it is read by <see cref="IStreamStore.ReadAsync"/>.
/// </summary>
internal static class StreamStoreExtensions
{
    /// <summary>
    /// Finds the range of <c>$all</c> or of a virtual stream in one kind of position: by sequence,
    /// zero to the head for <c>$all</c> and a virtual stream's own first and last events at or
    /// below the head; by ordinal, the lowest and highest ordinal assigned.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="stream">The stream; <c>$all</c> or a virtual stream.</param>
    /// <param name="kind">The kind of position the stream is read in: a sequence or an ordinal.</param>
    /// <param name="head">The head of the sequence the range ends at; not used by ordinal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The range, or <see langword="null"/> where the stream has nothing in that kind of position.</returns>
    public static async Task<StreamRange?> GetRangeAsync(this IStreamStore store, StreamDescriptor stream, StreamPositionKind kind, long head, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stream);
        if (kind == StreamPositionKind.Ordinal)
        {
            return await store.GetOrdinalRangeAsync(RequireVirtual(stream), cancellationToken).ConfigureAwait(false);
        }

        if (stream.Shape == StreamShape.All)
        {
            return head > 0 ? StreamRange.From(StreamPositionKind.Sequence, 0, head) : null;
        }

        return await store.GetVirtualStreamRangeAsync(RequireVirtual(stream), head, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one page of <c>$all</c> or of a virtual stream in one kind of position: forwards from
    /// <paramref name="from"/> upwards, backwards from it downwards. By sequence a forwards page
    /// holds nothing above <paramref name="head"/>; by ordinal no head bounds it.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="stream">The stream; <c>$all</c> or a virtual stream.</param>
    /// <param name="kind">The kind of position the stream is read in: a sequence or an ordinal.</param>
    /// <param name="direction">The direction to read in.</param>
    /// <param name="from">Where to begin, inclusive, in the reading direction.</param>
    /// <param name="head">The highest sequence a forwards page may hold; not used by ordinal.</param>
    /// <param name="count">The most events to return. Positive.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The events of the page, in the reading direction; fewer than asked means the end was reached.</returns>
    public static Task<IReadOnlyList<EventRecord>> ReadPageAsync(this IStreamStore store, StreamDescriptor stream, StreamPositionKind kind, Direction direction, long from, long head, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stream);
        if (kind == StreamPositionKind.Ordinal)
        {
            return store.ReadByOrdinalAsync(RequireVirtual(stream), direction, from, count, cancellationToken);
        }

        return stream.Shape == StreamShape.All
            ? store.ReadAllAsync(direction, from, head, count, cancellationToken)
            : store.ReadVirtualAsync(RequireVirtual(stream), direction, from, head, count, cancellationToken);
    }

    private static VirtualStreamName RequireVirtual(StreamDescriptor stream) =>
        stream.Shape == StreamShape.Virtual
            ? stream.Virtual
            : throw new ArgumentException($"The stream '{stream.Name}' is neither $all nor a virtual stream, and is read as a plain stream is.", nameof(stream));
}
