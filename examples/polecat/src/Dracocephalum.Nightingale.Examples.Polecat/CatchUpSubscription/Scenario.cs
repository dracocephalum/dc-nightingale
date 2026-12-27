using System.Text;

using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;

namespace Dracocephalum.Nightingale.Examples.Polecat.CatchUpSubscription;

/// <summary>
/// Two catch-up subscriptions against a Nightingale server, step by step: one to a stream from its
/// start, which catches up on what is there and then goes live, and one to <c>$all</c> from its
/// end, which sees only what comes after. The program prints the steps; the test project asserts
/// the report. Both run the same code, so the sample can never drift from what is verified.
/// </summary>
public static class Scenario
{
    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Stream">The stream the run subscribed to.</param>
    /// <param name="AppendedPosition">The position of the last event appended before anyone subscribed.</param>
    /// <param name="ConfirmedStreamLast">Where the stream ended when the stream subscription was confirmed.</param>
    /// <param name="CaughtUp">Event types delivered before the subscription reported it had caught up.</param>
    /// <param name="CaughtUpStreamLast">Where the stream ended when the caught-up note was sent.</param>
    /// <param name="AllConfirmedStreamLast">Where the stream ended when the <c>$all</c> subscription was confirmed.</param>
    /// <param name="Live">Event types the stream subscription delivered live.</param>
    /// <param name="AllLive">Stream and type of every event the <c>$all</c> subscription delivered live, in position order.</param>
    /// <param name="FilteredCaughtUp">Event types the filtered <c>$all</c> subscription delivered before it reported it had caught up.</param>
    /// <param name="FilteredCheckpoint">The position the filtered subscription's checkpoint carried: the last examined, which the filter did not keep.</param>
    /// <param name="PersistentDelivered">Event types the filtered persistent subscription delivered and the run acknowledged.</param>
    /// <param name="PersistentCheckpoint">The persistent subscription's checkpoint as the store has it once the orders were acknowledged.</param>
    public sealed record Report(
        string Stream,
        long AppendedPosition,
        StreamPosition? ConfirmedStreamLast,
        IReadOnlyList<string> CaughtUp,
        StreamPosition? CaughtUpStreamLast,
        StreamPosition? AllConfirmedStreamLast,
        IReadOnlyList<string> Live,
        IReadOnlyList<string> AllLive,
        IReadOnlyList<string> FilteredCaughtUp,
        StreamPosition? FilteredCheckpoint,
        IReadOnlyList<string> PersistentDelivered,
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

        var tenant = await run.CreateTenantAsync("catch-up-subscription", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; its streams and its $all live there and nowhere else.").ConfigureAwait(false);

        await using var connection = run.Server.Connect(tenant);
        await output.WriteLineAsync($"2. Connected to the run's server at {run.Server.Address} as the administrator, working in the tenant.").ConfigureAwait(false);

        var client = connection.Client;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var orders = "orders-" + suffix;
        var shipments = "shipments-" + suffix;

        var appended = await client.GetStream(orders).AppendAsync(StreamState.NoStream, [CreateEvent("order_placed"), CreateEvent("order_paid")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"3. Appended two events to {orders} before anyone subscribed; the last sits at position {appended.Sequence}.").ConfigureAwait(false);

        await using var streamSubscription = client.GetStream(orders).SubscribeAsync(StreamPosition.Start, cancellationToken: cancellationToken);
        var streamMessages = streamSubscription.Messages.GetAsyncEnumerator(cancellationToken);
        var confirmed = await streamSubscription.Confirmed.ConfigureAwait(false);
        var caughtUp = new List<string>();
        var caughtUpNote = await ReadUntil<SubscriptionMessage.CaughtUp>(streamMessages, caughtUp).ConfigureAwait(false);
        await output.WriteLineAsync($"4. Subscribed to {orders} from the start: confirmed with the stream's last, {confirmed.StreamLast?.Value}; caught up after {string.Join(", ", caughtUp)}; the stream's last, {caughtUpNote.StreamLast?.Value}.").ConfigureAwait(false);

        await ExampleMark.WaitUntilCoversAsync(client, appended.Sequence, cancellationToken).ConfigureAwait(false);
        await using var allSubscription = client.GetStream(StreamNames.All).SubscribeAsync(StreamPosition.End, cancellationToken: cancellationToken);
        var allMessages = allSubscription.Messages.GetAsyncEnumerator(cancellationToken);
        var allConfirmed = await allSubscription.Confirmed.ConfigureAwait(false);
        await ReadUntil<SubscriptionMessage.CaughtUp>(allMessages, []).ConfigureAwait(false);
        await output.WriteLineAsync($"5. Once the store's mark covered position {appended.Sequence}, subscribed to $all from the end: confirmed at position {allConfirmed.StreamLast?.Value}; nothing to catch up on.").ConfigureAwait(false);

        await client.GetStream(orders).AppendAsync(1, [CreateEvent("order_shipped")], cancellationToken).ConfigureAwait(false);
        await client.GetStream(shipments).AppendAsync(StreamState.NoStream, [CreateEvent("shipment_dispatched")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"6. Appended one event to {orders} and one to {shipments} while both subscriptions were live.").ConfigureAwait(false);

        var live = new List<string>();
        await ReadUntil<SubscriptionMessage.CaughtUp>(streamMessages, live).ConfigureAwait(false);
        await output.WriteLineAsync($"7. The stream subscription delivered {string.Join(", ", live)} and caught up again.").ConfigureAwait(false);

        var allLive = new List<string>();
        while (allLive.Count < 2)
        {
            await ReadUntil<SubscriptionMessage.CaughtUp>(allMessages, allLive, describe: record => record.Stream + ":" + record.Type).ConfigureAwait(false);
        }

        await output.WriteLineAsync($"8. The $all subscription delivered {string.Join(", ", allLive)} in position order.").ConfigureAwait(false);

        // A filter keeps, of $all, the events whose stream name or type begins with a prefix;
        // the shipment's position is examined and not delivered, and a checkpoint carries it.
        await using var filteredSubscription = client.GetStream(StreamNames.All).SubscribeAsync(StreamPosition.Start, EventTypeFilter.Prefix("order_"), checkpointInterval: 1, cancellationToken: cancellationToken);
        var filteredMessages = filteredSubscription.Messages.GetAsyncEnumerator(cancellationToken);
        var filteredCaughtUp = new List<string>();
        StreamPosition? checkpointed = null;
        while (await filteredMessages.MoveNextAsync().ConfigureAwait(false) && filteredMessages.Current is not SubscriptionMessage.CaughtUp)
        {
            switch (filteredMessages.Current)
            {
                case SubscriptionMessage.Recorded recorded:
                    filteredCaughtUp.Add(recorded.Record.Type);
                    break;
                case SubscriptionMessage.Checkpoint checkpoint:
                    checkpointed = checkpoint.Position;
                    break;
                default:
                    break;
            }
        }

        await filteredMessages.DisposeAsync().ConfigureAwait(false);
        await output.WriteLineAsync($"9. Subscribed to $all from the start with the filter EventTypeFilter.Prefix(\"order_\"): caught up after {string.Join(", ", filteredCaughtUp)}, the shipment left out, and a checkpoint at {checkpointed} let the position move past it.").ConfigureAwait(false);

        // A persistent persistent subscription takes the same filter, fixed when it is created; its checkpoint
        // advances over what the filter did not keep, so a consumer coming back reads nothing twice.
        const string name = "orders-only";
        await client.GetStream(StreamNames.All).GetPersistentSubscription(name).CreateAsync(PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, Filter = StreamFilter.Prefix("orders-"), CheckpointUpperBound = 1, CheckpointLowerBound = 1 }, cancellationToken).ConfigureAwait(false);
        var persistentDelivered = new List<string>();
        await using (var persistentSubscription = await client.GetStream(StreamNames.All).GetPersistentSubscription(name).ConnectAsync(bufferSize: 5, cancellationToken).ConfigureAwait(false))
        {
            var persistentMessages = persistentSubscription.GetAsyncEnumerator(cancellationToken);
            while (persistentDelivered.Count < 3 && await persistentMessages.MoveNextAsync().ConfigureAwait(false))
            {
                persistentDelivered.Add(persistentMessages.Current.Record.Type);
                await persistentSubscription.AckAsync(persistentMessages.Current.Record.Id).ConfigureAwait(false);
            }

            await persistentMessages.DisposeAsync().ConfigureAwait(false);
        }

        var persistentCheckpoint = await WaitForCheckpointAsync(client, name, checkpointed ?? StreamPosition.Sequence.Start, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"10. Created the persistent subscription {name} over $all with the filter StreamFilter.Prefix(\"orders-\"), consumed and acknowledged {string.Join(", ", persistentDelivered)}; its checkpoint stands at {persistentCheckpoint}, the shipment's position, which the filter examined and did not keep.").ConfigureAwait(false);

        await streamMessages.DisposeAsync().ConfigureAwait(false);
        await allMessages.DisposeAsync().ConfigureAwait(false);
        await output.WriteLineAsync("11. Disposed the subscriptions.").ConfigureAwait(false);

        return new Report(orders, appended.Sequence, confirmed.StreamLast, caughtUp, caughtUpNote.StreamLast, allConfirmed.StreamLast, live, allLive, filteredCaughtUp, checkpointed, persistentDelivered, persistentCheckpoint);
    }

    /// <summary>Asks about the persistent subscription until its checkpoint, written after the acknowledgements, has reached a position.</summary>
    private static async Task<StreamPosition?> WaitForCheckpointAsync(NightingaleClient client, string name, StreamPosition expected, CancellationToken cancellationToken)
    {
        var deadline = TimeProvider.System.GetUtcNow() + TimeSpan.FromSeconds(10);
        while (true)
        {
            var info = await client.GetStream(StreamNames.All).GetPersistentSubscription(name).GetInfoAsync(cancellationToken).ConfigureAwait(false);
            if (info.Checkpoint >= expected || TimeProvider.System.GetUtcNow() > deadline)
            {
                return info.Checkpoint;
            }

            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads messages, collecting the events, until a message of the given kind arrives.</summary>
    private static async Task<T> ReadUntil<T>(IAsyncEnumerator<SubscriptionMessage> messages, List<string> events, Func<EventRecord, string>? describe = null)
        where T : SubscriptionMessage
    {
        while (await messages.MoveNextAsync().ConfigureAwait(false))
        {
            switch (messages.Current)
            {
                case SubscriptionMessage.Recorded recorded:
                    events.Add(describe is null ? recorded.Record.Type : describe(recorded.Record));
                    break;
                case T note:
                    return note;
                default:
                    break;
            }
        }

        throw new InvalidOperationException("The subscription ended before the expected note.");
    }

    private static EventData CreateEvent(string type) =>
        new(Guid.NewGuid(), type, Encoding.UTF8.GetBytes("{\"orderId\":1}"));
}
