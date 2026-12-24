namespace Dracocephalum.Nightingale.Server;

/// <summary>What a reader by ordinal asks of a tail beyond its own members.</summary>
internal static class StoreTailExtensions
{
    /// <summary>
    /// Waits until there may be more numbered events to read, which is what a reader by ordinal
    /// does once it has read every numbered row: if the sequencer had passed the head the reader
    /// last observed, it waits for the tail to move beyond it; otherwise it waits for the
    /// numbering to reach that head, because the rows the reader is waiting for are committed and
    /// only not numbered yet, and looks again when it has.
    /// </summary>
    /// <remarks>
    /// How far the sequencer had come is taken before the read, never after it. Taken after, the
    /// answer can be "through the head" for a row the sequencer numbered between the read and
    /// the question: the read missed it, the reader then waits for the tail to move, and on a
    /// store nothing more is appended to it waits for good with the row never delivered.
    /// </remarks>
    /// <param name="tail">The tail of the sequence the reader's events are in.</param>
    /// <param name="numberedBeforeRead">How far the sequencer had numbered when the reader began the read it has just finished.</param>
    /// <param name="observed">The head the reader last took from the tail.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The head to observe next: a new one after an advance, the same one once it is numbered.</returns>
    public static async Task<long> WaitForMoreNumberedAsync(this IStoreTail tail, long numberedBeforeRead, long observed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tail);
        if (numberedBeforeRead >= observed)
        {
            return await tail.WaitForAdvanceAsync(observed, cancellationToken).ConfigureAwait(false);
        }

        await tail.WaitForNumberedAsync(observed, cancellationToken).ConfigureAwait(false);
        return observed;
    }
}
