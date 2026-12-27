using System.Text;

using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;

namespace Dracocephalum.Nightingale.Examples.Polecat.ClusterRedirect;

/// <summary>
/// Two server instances over one store, step by step: a persistent subscription runs in
/// the instance its consumer connected to, and a client that asks the other instance for that
/// persistent subscription is sent to the right one and goes there on its own, the way the reference client
/// follows a not-leader answer. A second consumer asked of the wrong instance ends up refused
/// by the right one, and a replay asked of the wrong instance reaches the consumer at once. The
/// program prints the steps; the test project asserts the report. Both run the same code, so the
/// sample can never drift from what is verified.
/// </summary>
public static class Scenario
{
    private const string Stream = "orders-1";
    private const string SubscriptionName = "billing";

    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Delivered">The types the consumer received before the replay.</param>
    /// <param name="SecondConsumerRefusal">The name of the exception the second consumer got, asked of the other instance.</param>
    /// <param name="Replayed">How many messages the replay, asked of the other instance, put back.</param>
    /// <param name="ReplayedType">The type of the event the consumer received after the replay.</param>
    /// <param name="ReadInRotation">How many events two reads returned to a client given both instances in one connection string.</param>
    public sealed record Report(
        IReadOnlyList<string> Delivered,
        string SecondConsumerRefusal,
        int Replayed,
        string ReplayedType,
        int ReadInRotation);

    /// <summary>Runs the scenario.</summary>
    /// <param name="run">The run the scenario is part of: its database, its server, and a tenant for the scenario.</param>
    /// <param name="output">Where the steps are narrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async Task<Report> RunAsync(ExampleRun run, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        var tenant = await run.CreateTenantAsync("cluster-redirect", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; its stream and its persistent subscription live there and nowhere else.").ConfigureAwait(false);

        var first = run.Server;
        await using var second = await run.StartServerAsync(cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"2. Two instances over one store: the run's server at {first.Address} and a second at {second.Address}, each advertising the address it listens on.").ConfigureAwait(false);

        await using var toFirst = first.Connect(tenant);
        await using var toSecond = second.Connect(tenant);

        await toSecond.Client.GetStream(Stream).AppendAsync(StreamState.NoStream, [CreateEvent("order_placed"), CreateEvent("order_paid")], cancellationToken).ConfigureAwait(false);
        await toSecond.Client.GetStream(Stream).GetPersistentSubscription(SubscriptionName).CreateAsync(PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, MaxSubscriberCount = 1 }, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync("3. Through the second instance: appended two events and created the persistent subscription with room for one consumer, which any instance serves.").ConfigureAwait(false);

        var delivered = new List<string>();
        await using var consumer = await toFirst.Client.GetStream(Stream).GetPersistentSubscription(SubscriptionName).ConnectAsync(bufferSize: 5, cancellationToken).ConfigureAwait(false);
        var messages = consumer.GetAsyncEnumerator(cancellationToken);
        await messages.MoveNextAsync().ConfigureAwait(false);
        var placed = messages.Current.Record;
        delivered.Add(placed.Type);
        await messages.MoveNextAsync().ConfigureAwait(false);
        var paid = messages.Current.Record;
        delivered.Add(paid.Type);
        await consumer.NackAsync(NackAction.Park, "payment gateway down", placed.Id).ConfigureAwait(false);
        await consumer.AckAsync(paid.Id).ConfigureAwait(false);
        await output.WriteLineAsync($"4. A consumer connected to the first instance, which now runs the persistent subscription; it received {string.Join(", ", delivered)}, parked the first and acknowledged the second.").ConfigureAwait(false);

        string refusal;
        try
        {
            await using var intruder = await toSecond.Client.GetStream(Stream).GetPersistentSubscription(SubscriptionName).ConnectAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            refusal = "nothing";
        }
        catch (ConsumerLimitReachedException)
        {
            refusal = nameof(ConsumerLimitReachedException);
        }

        await output.WriteLineAsync($"5. A second consumer asked the second instance, was sent to the first, and was refused there, where the persistent subscription's limit is kept: {refusal}.").ConfigureAwait(false);

        var replayed = await ReplayWhenParkedAsync(toSecond.Client, placed.Revision, cancellationToken).ConfigureAwait(false);
        await messages.MoveNextAsync().ConfigureAwait(false);
        var replayedType = messages.Current.Record.Type;
        await consumer.AckAsync(messages.Current.Record.Id).ConfigureAwait(false);
        await output.WriteLineAsync($"6. Replayed the parked message through the second instance: sent to the first, {replayed} put back, and the consumer received the {replayedType} at once.").ConfigureAwait(false);

        var readInRotation = 0;
        await using (var toBoth = ExampleConnection.ToCluster(tenant, first, second))
        {
            for (var read = 0; read < 2; read++)
            {
                await using var result = toBoth.Client.GetStream(Stream).ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: cancellationToken);
                await foreach (var record in result.WithCancellation(cancellationToken).ConfigureAwait(false))
                {
                    readInRotation++;
                }
            }

            await output.WriteLineAsync($"7. A client opened from {toBoth.ConnectionString}, both instances in one connection string, read the stream twice, one read from each in rotation: {readInRotation} events.").ConfigureAwait(false);
        }

        await messages.DisposeAsync().ConfigureAwait(false);
        await output.WriteLineAsync("8. Disposed the consumer.").ConfigureAwait(false);

        return new Report(delivered, refusal, replayed, replayedType, readInRotation);
    }

    private static EventData CreateEvent(string type) =>
        new(Guid.NewGuid(), type, Encoding.UTF8.GetBytes("{\"orderId\":1}"));

    /// <summary>
    /// Replays the parked message by its number in the persistent subscription's numbering, the revision for a
    /// persistent subscription over a plain stream. A refusal is one-way, so the park may not have landed when the
    /// replay is asked for; it is asked again shortly, as an operator's tool would.
    /// </summary>
    private static async Task<int> ReplayWhenParkedAsync(NightingaleClient client, long revision, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await client.GetStream(Stream).GetPersistentSubscription(SubscriptionName).ReplayParkedAsync(revision, cancellationToken).ConfigureAwait(false);
            }
            catch (ParkedMessageNotFoundException) when (attempt < 50)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
