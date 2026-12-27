using System.Text;

using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;
using Dracocephalum.Nightingale.Server;

namespace Dracocephalum.Nightingale.Examples.Polecat.CategoryOrdinals;

/// <summary>
/// The virtual streams under ordinal numbering, step by step, against a server whose store was
/// initialized with ordinals: a category read whose numbers are dense, so its bounds are a count;
/// an event-type read the same way; a subscription that is confirmed with an ordinal and delivers
/// the next one; and a deleted stream leaving holes the reader skips and never reuses. The program
/// prints the steps; the test project asserts the report. Both run the same code, so the sample
/// can never drift from what is verified.
/// </summary>
public static class Scenario
{
    private const string Category = "$ce-orders";

    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Ordinals">The ordinals the category read returned, with the position each sits at.</param>
    /// <param name="OrdinalRange">The range the category read reported.</param>
    /// <param name="ByType">The ordinals the event-type read returned.</param>
    /// <param name="ConfirmedStreamLast">The ordinal the category subscription was confirmed with.</param>
    /// <param name="LiveOrdinal">The ordinal the subscription delivered live.</param>
    /// <param name="AfterDelete">The ordinals the category read returned after a stream was deleted.</param>
    /// <param name="AfterDeleteRange">The range after the delete, holes included.</param>
    /// <param name="PersistentOrdinals">The ordinals a persistent subscription created under ordinal numbering delivered.</param>
    /// <param name="PersistentCheckpoint">The persistent subscription's checkpoint, an ordinal, when its consumer reconnected.</param>
    public sealed record Report(
        IReadOnlyList<(long Ordinal, long Position)> Ordinals,
        StreamRange OrdinalRange,
        IReadOnlyList<long> ByType,
        StreamPosition? ConfirmedStreamLast,
        long LiveOrdinal,
        IReadOnlyList<long> AfterDelete,
        StreamRange AfterDeleteRange,
        IReadOnlyList<long> PersistentOrdinals,
        StreamPosition? PersistentCheckpoint);

    /// <summary>Runs the scenario.</summary>
    /// <param name="run">The run the scenario is part of: its database, its server, and a tenant for the scenario.</param>
    /// <param name="output">Where the steps are narrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async Task<Report> RunAsync(ExampleRun run, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        var tenant = await run.CreateTenantAsync("category-ordinals", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; its ordinals are numbered within it, from 0.").ConfigureAwait(false);

        await using var server = await run.StartServerAsync(cancellationToken, options => options.Deletion.Allowed = DeletionLevel.Archive).ConfigureAwait(false);
        await output.WriteLineAsync($"2. Started a server at {server.Address} with deletion allowed for step 7, over the run's store, which was initialized with ordinals.").ConfigureAwait(false);

        await using var connection = server.Connect(tenant);
        var client = connection.Client;

        await client.GetStream("orders-1").AppendAsync(StreamState.NoStream, [CreateEvent("order_placed"), CreateEvent("order_paid")], cancellationToken).ConfigureAwait(false);
        await client.GetStream("shipments-1").AppendAsync(StreamState.NoStream, [CreateEvent("shipment_dispatched")], cancellationToken).ConfigureAwait(false);
        await client.GetStream("orders-2").AppendAsync(StreamState.NoStream, [CreateEvent("order_placed")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync("3. Appended to orders-1, shipments-1 and orders-2: four events at four positions in a row, three of them orders.").ConfigureAwait(false);

        var (ordinals, ordinalRange) = await ReadNumberedAsync(client, Category, expectedLast: 2, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"4. Read {Category} by ordinal: {string.Join(", ", ordinals.Select(pair => $"{pair.Ordinal} at position {pair.Position}"))}; range {ordinalRange.First.Value}..{ordinalRange.Last.Value}, dense, so the count is {ordinalRange.Last.Value - ordinalRange.First.Value + 1} by subtraction.").ConfigureAwait(false);

        var (byType, _) = await ReadNumberedAsync(client, "$et-order_placed", expectedLast: 1, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"5. Read $et-order_placed by ordinal: {string.Join(", ", byType.Select(pair => pair.Ordinal))}, numbered on its own.").ConfigureAwait(false);

        await using var subscription = client.GetStream(Category).SubscribeAsync(StreamPosition.Ordinal.End, cancellationToken: cancellationToken);
        var messages = subscription.Messages.GetAsyncEnumerator(cancellationToken);
        var confirmed = await subscription.Confirmed.ConfigureAwait(false);
        await output.WriteLineAsync($"6. Subscribed to {Category} by ordinal from the end: confirmed at ordinal {confirmed.StreamLast?.Value}.").ConfigureAwait(false);

        await client.GetStream("orders-1").ArchiveAsync(StreamState.Any, cancellationToken).ConfigureAwait(false);
        await client.GetStream("orders-3").AppendAsync(StreamState.NoStream, [CreateEvent("order_placed")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync("7. Deleted orders-1, whose two events held ordinals 0 and 1, then appended to orders-3.").ConfigureAwait(false);

        long? live = null;
        while (live is null && await messages.MoveNextAsync().ConfigureAwait(false))
        {
            if (messages.Current is SubscriptionMessage.Recorded recorded)
            {
                live = recorded.Record.Ordinal;
            }
        }

        await output.WriteLineAsync($"8. The subscription delivered orders-3's event as ordinal {live}: the next number, never one of the deleted stream's.").ConfigureAwait(false);

        var (afterDelete, afterDeleteRange) = await ReadNumberedAsync(client, Category, expectedLast: 3, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"9. Read {Category} by ordinal again: {string.Join(", ", afterDelete.Select(pair => pair.Ordinal))}; range {afterDeleteRange.First.Value}..{afterDeleteRange.Last.Value} still count the holes, which the reader skips.").ConfigureAwait(false);

        await messages.DisposeAsync().ConfigureAwait(false);
        await output.WriteLineAsync("10. Disposed the subscription.").ConfigureAwait(false);

        await client.GetStream(Category).GetPersistentSubscription("billing").CreateAsync(PersistentSubscriptionSettings.Default with { Start = StreamPosition.Ordinal.Start }, cancellationToken).ConfigureAwait(false);
        var persistentOrdinals = new List<long>();
        await using (var persistent = await client.GetStream(Category).GetPersistentSubscription("billing").ConnectAsync(cancellationToken: cancellationToken))
        {
            await foreach (var message in persistent.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                persistentOrdinals.Add(message.Record.Ordinal ?? throw new InvalidOperationException("The persistent subscription delivered an event without its ordinal."));
                await persistent.AckAsync(message.Record.Id).ConfigureAwait(false);
                if (persistentOrdinals.Count == 2)
                {
                    break;
                }
            }

            // Disposing the subscription leaves cleanly: the server applies the acknowledgement
            // already on the wire before it ends the call, so the event does not come again.
        }

        await output.WriteLineAsync($"11. Created the persistent subscription billing over {Category} under ordinal numbering, from the start, and acknowledged ordinals {string.Join(", ", persistentOrdinals)}: the numbering is the persistent subscription's for life.").ConfigureAwait(false);

        StreamPosition? persistentCheckpoint;
        await using (var persistent = await client.GetStream(Category).GetPersistentSubscription("billing").ConnectAsync(cancellationToken: cancellationToken))
        {
            persistentCheckpoint = (await persistent.Confirmed.ConfigureAwait(false)).Checkpoint;
        }

        await output.WriteLineAsync($"12. Reconnected to the persistent subscription: confirmed at checkpoint {persistentCheckpoint}, an ordinal, never a position.").ConfigureAwait(false);

        return new Report(
            ordinals,
            ordinalRange,
            byType.Select(pair => pair.Ordinal).ToList(),
            confirmed.StreamLast,
            live ?? throw new InvalidOperationException("The subscription ended before delivering the event."),
            afterDelete.Select(pair => pair.Ordinal).ToList(),
            afterDeleteRange,
            persistentOrdinals,
            persistentCheckpoint);
    }

    private static EventData CreateEvent(string type) =>
        new(Guid.NewGuid(), type, Encoding.UTF8.GetBytes("{\"orderId\":1}"));

    /// <summary>
    /// Reads a virtual stream by ordinal once the sequencer, which runs behind the store's head on
    /// its own cadence, has reached the expected last ordinal.
    /// </summary>
    private static async Task<(List<(long Ordinal, long Position)> Events, StreamRange Head)> ReadNumberedAsync(NightingaleClient client, string stream, long expectedLast, CancellationToken cancellationToken)
    {
        // Generous, because the sequencer runs behind the tail's polling and its first batch on a
        // freshly created database compiles a large statement; a loaded server takes its time.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            // Each read is consumed to its end, so the server completes the call itself; a read
            // that is abandoned after its head is cancelled while it is still paging.
            var events = new List<(long Ordinal, long Position)>();
            StreamRange? head;
            await using (var read = client.GetStream(stream).ReadAsync(Direction.Forwards, StreamPosition.Ordinal.Start, cancellationToken: timeout.Token))
            {
                head = await read.StreamRange.ConfigureAwait(false);
                await foreach (var record in read.WithCancellation(timeout.Token).ConfigureAwait(false))
                {
                    events.Add((record.Ordinal ?? throw new InvalidOperationException("An ordinal read returned an event without its ordinal."), record.Sequence));
                }
            }

            if (head is not null && head.Last.Value >= expectedLast)
            {
                return (events, head);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token).ConfigureAwait(false);
        }
    }
}
