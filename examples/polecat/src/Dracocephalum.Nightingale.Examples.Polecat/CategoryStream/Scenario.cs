using System.Text;

using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;

namespace Dracocephalum.Nightingale.Examples.Polecat.CategoryStream;

/// <summary>
/// The virtual streams against a Nightingale server, step by step: a category stream and an
/// event-type stream read across several plain streams, and a subscription to the category that
/// sees what lands in its streams and nothing else. The program prints the steps; the test project
/// asserts the report. Both run the same code, so the sample can never drift from what is
/// verified.
/// </summary>
public static class Scenario
{
    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Category">Stream and type of every event the category stream returned, in position order.</param>
    /// <param name="CategoryRange">The range the category read reported.</param>
    /// <param name="ByType">Streams of every event the event-type stream returned, in position order.</param>
    /// <param name="ConfirmedStreamLast">Where the stream ended when the category subscription was confirmed.</param>
    /// <param name="Live">Stream and type of every event the category subscription delivered live.</param>
    public sealed record Report(
        IReadOnlyList<string> Category,
        StreamRange CategoryRange,
        IReadOnlyList<string> ByType,
        StreamPosition? ConfirmedStreamLast,
        IReadOnlyList<string> Live);

    /// <summary>Runs the scenario.</summary>
    /// <param name="run">The run the scenario is part of: its database, its server, and a tenant for the scenario.</param>
    /// <param name="output">Where the steps are narrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async Task<Report> RunAsync(ExampleRun run, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        var tenant = await run.CreateTenantAsync("category-stream", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; its streams and its virtual streams live there and nowhere else.").ConfigureAwait(false);

        await using var connection = run.Server.Connect(tenant);
        await output.WriteLineAsync($"2. Connected to the run's server at {run.Server.Address} as the administrator, working in the tenant.").ConfigureAwait(false);

        var client = connection.Client;

        await client.AppendToStreamAsync("orders-1", StreamState.NoStream, [CreateEvent("order_placed"), CreateEvent("order_paid")], cancellationToken).ConfigureAwait(false);
        await client.AppendToStreamAsync("shipments-1", StreamState.NoStream, [CreateEvent("shipment_dispatched")], cancellationToken).ConfigureAwait(false);
        var appended = await client.AppendToStreamAsync("orders-2", StreamState.NoStream, [CreateEvent("order_placed")], cancellationToken).ConfigureAwait(false);
        await ExampleMark.WaitUntilCoversAsync(client, appended.Sequence, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"3. Appended to orders-1, shipments-1 and orders-2: four events, two categories, three types; the store's mark covers them, at position {appended.Sequence}, which a read of a virtual stream stops at.").ConfigureAwait(false);

        var category = new List<string>();
        StreamRange? categoryRange;
        await using (var read = client.ReadStreamAsync(Direction.Forwards, "$ce-orders", StreamPosition.Start, cancellationToken: cancellationToken))
        {
            categoryRange = await read.StreamRange.ConfigureAwait(false);
            await foreach (var record in read.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                category.Add(record.Stream + ":" + record.Type);
            }
        }

        await output.WriteLineAsync($"4. Read $ce-orders: {string.Join(", ", category)}; range {categoryRange?.First.Value}..{categoryRange?.Last.Value}, the category's own, not the store's.").ConfigureAwait(false);

        var byType = new List<string>();
        await using (var read = client.ReadStreamAsync(Direction.Forwards, "$et-order_placed", StreamPosition.Start, cancellationToken: cancellationToken))
        {
            await foreach (var record in read.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                byType.Add(record.Stream);
            }
        }

        await output.WriteLineAsync($"5. Read $et-order_placed: one from each of {string.Join(", ", byType)}.").ConfigureAwait(false);

        await using var subscription = client.SubscribeToStreamAsync("$ce-orders", StreamPosition.End, cancellationToken: cancellationToken);
        var messages = subscription.Messages.GetAsyncEnumerator(cancellationToken);
        var confirmed = await subscription.Confirmed.ConfigureAwait(false);
        await output.WriteLineAsync($"6. Subscribed to $ce-orders from the end: confirmed at the category's last, position {confirmed.StreamLast?.Value}.").ConfigureAwait(false);

        await client.AppendToStreamAsync("shipments-1", StreamState.StreamRevision(0), [CreateEvent("shipment_delivered")], cancellationToken).ConfigureAwait(false);
        await client.AppendToStreamAsync("orders-3", StreamState.NoStream, [CreateEvent("order_placed")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync("7. Appended to shipments-1, which the subscription must not see, then to orders-3, which it must.").ConfigureAwait(false);

        var live = new List<string>();
        while (await messages.MoveNextAsync().ConfigureAwait(false))
        {
            if (messages.Current is SubscriptionMessage.Recorded recorded)
            {
                live.Add(recorded.Record.Stream + ":" + recorded.Record.Type);
            }
            else if (messages.Current is SubscriptionMessage.CaughtUp && live.Count > 0)
            {
                break;
            }
        }

        await output.WriteLineAsync($"8. The subscription delivered {string.Join(", ", live)} and nothing from shipments.").ConfigureAwait(false);

        await messages.DisposeAsync().ConfigureAwait(false);
        await output.WriteLineAsync("9. Disposed the subscription.").ConfigureAwait(false);

        return new Report(
            category,
            categoryRange ?? throw new InvalidOperationException("The read reported no range."),
            byType,
            confirmed.StreamLast,
            live);
    }

    private static EventData CreateEvent(string type) =>
        new(Guid.NewGuid(), type, Encoding.UTF8.GetBytes("{\"orderId\":1}"));
}
