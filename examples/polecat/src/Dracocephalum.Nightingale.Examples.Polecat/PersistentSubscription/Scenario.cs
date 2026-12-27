using System.Text;

using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;

namespace Dracocephalum.Nightingale.Examples.Polecat.PersistentSubscription;

/// <summary>
/// A persistent subscription against a Nightingale server, step by step: create it over a
/// stream, consume with acknowledgements, have one event retried and then parked, replay that one
/// parked message by itself, come back and resume from the checkpoint, and delete the persistent subscription. The
/// program prints the steps; the test project asserts the report.
/// </summary>
public static class Scenario
{
    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Delivered">Event types delivered by the first consumer, redeliveries included.</param>
    /// <param name="RetryCountOnRedelivery">The retry count the redelivered event carried.</param>
    /// <param name="Replayed">How many parked messages the replay put back.</param>
    /// <param name="ReplayedType">The type of the event the second consumer received first, the replayed one.</param>
    /// <param name="CheckpointOnReturn">The checkpoint the second consumer was confirmed with.</param>
    /// <param name="Info">What the server said about the persistent subscription while the second consumer waited, one message parked.</param>
    /// <param name="Listed">How many persistent subscriptions the stream's listing held.</param>
    /// <param name="Parked">The persistent subscription's parked messages at that moment.</param>
    /// <param name="CreatedAtFirst">Whether setting the persistent subscription up the first time created it.</param>
    /// <param name="CreatedAgain">Whether setting it up a second time, under the same settings, created it.</param>
    /// <param name="DifferingSettings">The settings a third setting-up, under another retry count, was refused for.</param>
    /// <param name="DeletedAtLast">Whether tearing the persistent subscription down deleted it.</param>
    /// <param name="DeletedAgain">Whether tearing it down a second time found one to delete.</param>
    public sealed record Report(
        IReadOnlyList<string> Delivered,
        int RetryCountOnRedelivery,
        int Replayed,
        string ReplayedType,
        StreamPosition? CheckpointOnReturn,
        PersistentSubscriptionInfo Info,
        int Listed,
        IReadOnlyList<ParkedMessageInfo> Parked,
        bool CreatedAtFirst,
        bool CreatedAgain,
        IReadOnlyList<string> DifferingSettings,
        bool DeletedAtLast,
        bool DeletedAgain);

    /// <summary>Runs the scenario.</summary>
    /// <param name="run">The run the scenario is part of: its database, its server, and a tenant for the scenario.</param>
    /// <param name="output">Where the steps are narrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async Task<Report> RunAsync(ExampleRun run, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        var tenant = await run.CreateTenantAsync("persistent-subscription", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; its stream and its persistent subscription live there and nowhere else.").ConfigureAwait(false);

        await using var connection = run.Server.Connect(tenant);
        await output.WriteLineAsync($"2. Connected to the run's server at {run.Server.Address} as the administrator, working in the tenant.").ConfigureAwait(false);

        var client = connection.Client;
        const string stream = "orders-1";
        const string name = "billing";
        var orders = client.GetStream(stream);
        var billing = orders.GetPersistentSubscription(name);

        await orders.AppendAsync(StreamState.NoStream, [CreateEvent("order_placed"), CreateEvent("order_paid"), CreateEvent("order_shipped")], cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"3. Appended three events to {stream}.").ConfigureAwait(false);

        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, MaxRetryCount = 1, CheckpointUpperBound = 1, CheckpointLowerBound = 1 };

        // Set up the way code does each time it starts: created where there is none, left alone
        // where it is there under these settings, and refused, unchanged, under any others.
        var createdAtFirst = await billing.CreateIfNotExistsAsync(settings, cancellationToken).ConfigureAwait(false);
        var createdAgain = await billing.CreateIfNotExistsAsync(settings, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> differingSettings;
        try
        {
            await billing.CreateIfNotExistsAsync(settings with { MaxRetryCount = 5 }, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("A persistent subscription set up under another retry count was accepted over the one that is there.");
        }
        catch (PersistentSubscriptionExistsException exists)
        {
            differingSettings = exists.DifferingSettings;
        }

        await output.WriteLineAsync($"4. Set up the persistent subscription {name} over {stream} from its start, one retry before parking: created the first time ({createdAtFirst}), left as it was the second ({createdAgain}), and refused under another retry count, for {string.Join(", ", differingSettings)}.").ConfigureAwait(false);

        var delivered = new List<string>();
        var retryOnRedelivery = -1;
        await using (var subscription = await billing.ConnectAsync(bufferSize: 5, cancellationToken))
        {
            var confirmed = await subscription.Confirmed.ConfigureAwait(false);
            await output.WriteLineAsync($"5. Consumer connected; the persistent subscription's checkpoint is {confirmed.Checkpoint}, nothing acknowledged yet.").ConfigureAwait(false);

            var messages = subscription.GetAsyncEnumerator(cancellationToken);
            for (var seen = 0; seen < 4 && await messages.MoveNextAsync().ConfigureAwait(false); seen++)
            {
                var message = messages.Current;
                delivered.Add(message.Record.Type);
                switch (message.Record.Type)
                {
                    case "order_paid" when message.RetryCount == 0:
                        await subscription.NackAsync(NackAction.Retry, "payment gateway busy", message.Record.Id).ConfigureAwait(false);
                        break;
                    case "order_paid":
                        retryOnRedelivery = message.RetryCount;
                        await subscription.NackAsync(NackAction.Park, "payment gateway down", message.Record.Id).ConfigureAwait(false);
                        break;
                    default:
                        await subscription.AckAsync(message.Record.Id).ConfigureAwait(false);
                        break;
                }
            }

            await messages.DisposeAsync().ConfigureAwait(false);
            await output.WriteLineAsync($"6. Delivered {string.Join(", ", delivered)}: all three were in flight before the payment was refused, so it came back after the shipment with retry count {retryOnRedelivery}, and was parked on the second refusal.").ConfigureAwait(false);

            // Disposing the subscription leaves cleanly: the server applies the refusal already
            // on the wire, which parks the payment, before it ends the call.
        }

        string replayedType;
        StreamPosition? checkpointOnReturn;
        int replayed;
        PersistentSubscriptionInfo info;
        int listed;
        IReadOnlyList<ParkedMessageInfo> parked;
        await using (var subscription = await billing.ConnectAsync(bufferSize: 5, cancellationToken))
        {
            checkpointOnReturn = (await subscription.Confirmed.ConfigureAwait(false)).Checkpoint;
            await output.WriteLineAsync($"7. A new consumer was confirmed at checkpoint {checkpointOnReturn}; everything is acknowledged or parked, so it waits.").ConfigureAwait(false);

            info = await billing.GetInfoAsync(cancellationToken).ConfigureAwait(false);
            listed = (await client.ListPersistentSubscriptionsAsync(stream, cancellationToken).ConfigureAwait(false)).Count;
            parked = await billing.ListParkedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"8. Asked about the persistent subscription: running at {info.OwnerAddress}, checkpoint {info.Checkpoint} of {info.LastKnownPosition}, {info.ParkedCount} parked, {info.OutboxCount} on the outbox, {info.Live?.InFlightCount} in flight; the stream's listing holds {listed} persistent subscription. The parked message is revision {parked[0].Position}, redelivered {parked[0].RetryCount} time before it was parked: {parked[0].Reason}.").ConfigureAwait(false);

            replayed = await billing.ReplayParkedAsync(position: 1, cancellationToken).ConfigureAwait(false);
            var messages = subscription.GetAsyncEnumerator(cancellationToken);
            if (!await messages.MoveNextAsync().ConfigureAwait(false))
            {
                throw new InvalidOperationException("The replayed message was not delivered.");
            }

            replayedType = messages.Current.Record.Type;
            await subscription.AckAsync(messages.Current.Record.Id).ConfigureAwait(false);
            await messages.DisposeAsync().ConfigureAwait(false);
            await output.WriteLineAsync($"9. Replayed the one parked message at revision 1 while the consumer was connected: {replayed} moved to the persistent subscription's outbox, and the consumer received the {replayedType} at once and acknowledged it.").ConfigureAwait(false);
        }

        var deletedAtLast = await billing.DeleteIfExistsAsync(cancellationToken).ConfigureAwait(false);
        var deletedAgain = await billing.DeleteIfExistsAsync(cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"10. Deleted the persistent subscription ({deletedAtLast}); a second delete that takes there being none for no error found none ({deletedAgain}).").ConfigureAwait(false);

        return new Report(delivered, retryOnRedelivery, replayed, replayedType, checkpointOnReturn, info, listed, parked, createdAtFirst, createdAgain, differingSettings, deletedAtLast, deletedAgain);
    }

    private static EventData CreateEvent(string type) =>
        new(Guid.NewGuid(), type, Encoding.UTF8.GetBytes("{\"orderId\":1}"));
}
