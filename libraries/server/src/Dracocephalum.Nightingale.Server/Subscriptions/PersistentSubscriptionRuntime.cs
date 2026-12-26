using System.Text;
using System.Threading.Channels;

namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// A persistent subscription while consumers are connected to it, in memory in the instance
/// that owns its lease: it reads the subscription's stream from the checkpoint, delivers each event to one
/// consumer by the subscription's strategy, and keeps it in flight until it is acknowledged, refused or
/// timed out. What a consumer asks for is applied to the store to completion even when the consumer
/// leaves the moment it asked: its departure ends its deliveries, never the bookkeeping, and what
/// it had in flight goes back to the consumers that remain, not counted against the event. Every
/// write is fenced by the subscription's lease, and one the store refuses ends every consumer's call with
/// who owns the subscription now. The checkpoint, the order of delivery and the lease are
/// <c>DESIGN.md</c>, seam 5.
/// </summary>
internal sealed class PersistentSubscriptionRuntime : IAsyncDisposable
{
    private readonly IStreamStore _store;
    private readonly IStoreTail _tail;
    private readonly StreamRouter _router;
    private readonly IPersistentSubscriptionRepository _subscriptions;
    private readonly string _owner;
    private readonly TimeProvider _time;
    private readonly PersistentSubscriptionDefinition _definition;
    private readonly bool _bySequence;
    private readonly StreamPositionKind _positionKind;
    private readonly bool _byOrdinal;
    private readonly StreamDescriptor _stream;
    private readonly long? _from;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, InFlight> _inFlight = [];
    private readonly SortedDictionary<long, bool> _delivered = [];
    private readonly Queue<InFlight> _retries = [];
    private readonly HashSet<Guid> _queued = [];
    private readonly List<SubscriptionConsumer> _consumers = [];
    private readonly Channel<CatchUpSubscriptionMessage> _live = Channel.CreateBounded<CatchUpSubscriptionMessage>(new BoundedChannelOptions(1) { SingleReader = true, SingleWriter = true });
    private readonly Channel<bool> _wakes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly SemaphoreSlim _draining = new(1, 1);
    private readonly DateTimeOffset _startedAt;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _reader;
    private readonly Task _dispatcher;
    private readonly Task _drainer;
    private TaskCompletionSource _retryArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _consumersChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private InFlight? _heldLive;
    private int _roundRobin;
    private int _membership;
    private Exception? _failure;
    private long? _checkpoint;
    private long? _written;
    private long? _scannedThrough;
    private int _doneSinceWrite;
    private DateTimeOffset _lastWrite;

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionRuntime"/> class and starts reading; delivery begins when a consumer joins.</summary>
    /// <param name="router">The router a plain stream's events come through once the subscription has caught up.</param>
    /// <param name="subscriptions">The subscription repository.</param>
    /// <param name="owner">This instance, the one holding the subscription's lease, which every write names.</param>
    /// <param name="definition">The subscription as read from the store.</param>
    public PersistentSubscriptionRuntime(IStreamStore store, IStoreTail tail, StreamRouter router, IPersistentSubscriptionRepository subscriptions, string owner, TimeProvider time, PersistentSubscriptionDefinition definition)
    {
        _store = store;
        _tail = tail;
        _router = router;
        _subscriptions = subscriptions;
        _owner = owner;
        _time = time;
        _definition = definition;
        _checkpoint = definition.Checkpoint?.Value;
        _written = _checkpoint;
        _lastWrite = time.GetUtcNow();
        _startedAt = _lastWrite;
        _stream = StreamDescriptor.Parse(definition.Stream);
        _positionKind = definition.GetPositionKind();
        _byOrdinal = _positionKind == StreamPositionKind.Ordinal;
        _bySequence = _positionKind == StreamPositionKind.Sequence;

        // Where the feed starts is settled now, not on the reader's thread: from the end of $all or
        // a virtual stream by position means after the head as it is at this moment. A plain stream
        // from its end needs the stream's own head, and a virtual stream by ordinal its last
        // ordinal, which are reads the reader does.
        _from = _checkpoint is { } checkpoint
            ? checkpoint + 1
            : !definition.Settings.Start.IsEnd
                ? definition.Settings.Start.Value
                : _bySequence
                    ? tail.Head + 1
                    : null;

        _reader = Task.Run(() => ReadAsync(_stopping.Token));
        _dispatcher = Task.Run(() => DispatchAsync(_stopping.Token));
        _drainer = Task.Run(() => DrainOnWakeAsync(_stopping.Token));
        Delivery = WatchAsync();
    }

    /// <summary>Gets the subscription's checkpoint as it stands, or <see langword="null"/> when it has none yet.</summary>
    public StreamPosition? Checkpoint
    {
        get
        {
            lock (_gate)
            {
                return ToPosition(_checkpoint);
            }
        }
    }

    /// <summary>Gets a task that faults when delivery fails; every consumer's channel is then completed with the cause.</summary>
    public Task Delivery { get; }

    /// <summary>Gets the subscription as read from the store when it was started.</summary>
    public PersistentSubscriptionDefinition Definition => _definition;

    /// <summary>Gets how many consumers are connected.</summary>
    public int ConsumerCount
    {
        get
        {
            lock (_gate)
            {
                return _consumers.Count;
            }
        }
    }

    /// <summary>
    /// Adds a consumer: from now on the strategy may pick it. Its events arrive on its channel, in
    /// delivery order, and the channel is completed, with the cause, when the subscription has no more
    /// for it: a subscription that stopped, failed or was updated.
    /// </summary>
    /// <param name="bufferSize">How many delivered, unacknowledged events the consumer holds at once.</param>
    /// <param name="address">Where the consumer connected from.</param>
    /// <returns>The consumer; give it back with <see cref="Leave"/>.</returns>
    public SubscriptionConsumer Join(int bufferSize, string? address)
    {
        var consumer = new SubscriptionConsumer(bufferSize, address, _time.GetUtcNow());
        TaskCompletionSource changed;
        lock (_gate)
        {
            if (_failure is { } failure)
            {
                consumer.Outgoing.Writer.TryComplete(failure);
                return consumer;
            }

            _consumers.Add(consumer);
            _membership++;
            changed = _consumersChanged;
            _consumersChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
        return consumer;
    }

    /// <summary>
    /// Removes a consumer. What it had in flight goes back to be delivered to the consumers that
    /// remain, with its retry count as it was: the event did nothing wrong. What it had already
    /// asked for, an acknowledgement on its way, is still applied when it arrives.
    /// </summary>
    /// <param name="consumer">The consumer, as <see cref="Join"/> gave it.</param>
    public void Leave(SubscriptionConsumer consumer)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        TaskCompletionSource changed;
        TaskCompletionSource? arrived;
        lock (_gate)
        {
            if (!_consumers.Remove(consumer))
            {
                return;
            }

            // Queued in stream order, under the same lock that takes the consumer away: the
            // dispatcher, woken by either, finds all of them ahead of the next live event.
            var orphaned = _inFlight.Values.Where(flight => flight.ConsumerId == consumer.Id).OrderBy(flight => GetKey(flight.Record)).ToList();
            foreach (var flight in orphaned)
            {
                _inFlight.Remove(flight.Record.Id);
            }

            consumer.InFlightCount = 0;
            _membership++;
            changed = _consumersChanged;
            _consumersChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            arrived = QueueRetries(orphaned.Select(flight => flight with { ConsumerId = Guid.Empty, Deadline = default }));
        }

        consumer.Outgoing.Writer.TryComplete();
        changed.TrySetResult();
        arrived?.TrySetResult();
    }

    /// <summary>How the subscription stands right now: its consumers and what it has outstanding.</summary>
    /// <returns>The numbers, taken together under the subscription's lock.</returns>
    public PersistentSubscriptionLive Describe()
    {
        lock (_gate)
        {
            // An event's deadline is when it was sent plus the message timeout, and one not sent
            // yet has none; the oldest delivery is the earliest deadline, less that timeout.
            DateTimeOffset? oldest = null;
            foreach (var flight in _inFlight.Values)
            {
                if (flight.Deadline != default && (oldest is null || flight.Deadline < oldest))
                {
                    oldest = flight.Deadline;
                }
            }

            var consumers = _consumers.Select(consumer => new SubscriptionConsumerLive(consumer.ConnectedAt, consumer.Address, consumer.BufferSize, consumer.InFlightCount)).ToList();
            return new PersistentSubscriptionLive(
                consumers.Count > 0 ? consumers.Min(consumer => consumer.ConnectedAt) : _startedAt,
                _inFlight.Count,
                _retries.Count,
                consumers.Sum(consumer => consumer.BufferSize),
                ToPosition(_checkpoint),
                oldest - _definition.Settings.MessageTimeout,
                consumers.Count > 0 ? consumers[0].Address : null,
                _time.GetUtcNow(),
                consumers.Count,
                consumers);
        }
    }

    /// <summary>Wakes the subscription: it looks at its outbox and queues what is due, ahead of the stream. Coalesces.</summary>
    public void Wake() => _wakes.Writer.TryWrite(true);

    /// <summary>
    /// Ends every consumer's deliveries with a cause, and refuses any that joins after: the
    /// subscription was updated, or the instance lost its lease. The bookkeeping goes on until the
    /// subscription is disposed, so an acknowledgement that was on its way is still applied.
    /// </summary>
    /// <param name="cause">What every consumer's call ends with.</param>
    public void Fail(Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        List<SubscriptionConsumer> consumers;
        lock (_gate)
        {
            _failure ??= cause;
            consumers = [.. _consumers];
        }

        foreach (var consumer in consumers)
        {
            consumer.Outgoing.Writer.TryComplete(cause);
        }
    }

    /// <summary>A consumer is done with these events.</summary>
    /// <param name="ids">The event ids.</param>
    /// <returns>A task that completes when the checkpoint policy has been applied.</returns>
    public async Task AcknowledgeAsync(IEnumerable<Guid> ids)
    {
        var toDequeue = new List<long>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (!_inFlight.Remove(id, out var flight))
                {
                    continue;
                }

                ReleaseRoom(flight);
                MarkDone(GetKey(flight.Record));
                if (flight.FromOutbox)
                {
                    toDequeue.Add(flight.Record.Sequence);
                }
            }
        }

        foreach (var sequence in toDequeue)
        {
            await DequeueAsync(sequence).ConfigureAwait(false);
        }

        await WriteCheckpointIfDueAsync(false, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>A consumer could not process these events.</summary>
    /// <param name="ids">The event ids.</param>
    /// <param name="action">What to do with them.</param>
    /// <param name="reason">The consumer's reason, kept with a parked message.</param>
    /// <returns>A task that completes when the events are redelivered, parked or dropped.</returns>
    public async Task RefuseAsync(IEnumerable<Guid> ids, NackAction action, string reason)
    {
        var toPark = new List<InFlight>();
        var toDequeue = new List<long>();
        var toRedeliver = new List<InFlight>();
        TaskCompletionSource? arrived;
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (!_inFlight.Remove(id, out var flight))
                {
                    continue;
                }

                ReleaseRoom(flight);
                switch (action)
                {
                    case NackAction.Skip:
                        MarkDone(GetKey(flight.Record));
                        if (flight.FromOutbox)
                        {
                            toDequeue.Add(flight.Record.Sequence);
                        }

                        break;
                    case NackAction.Park:
                        MarkDone(GetKey(flight.Record));
                        toPark.Add(flight);
                        break;
                    default:
                        Requeue(flight, toPark, toRedeliver);
                        break;
                }
            }

            // Queued under the lock that gave the room back: the dispatcher, woken for the room,
            // finds them ahead of the next live event.
            arrived = QueueRetries(toRedeliver);
        }

        arrived?.TrySetResult();
        await ParkAllAsync(toPark, reason).ConfigureAwait(false);
        foreach (var sequence in toDequeue)
        {
            await DequeueAsync(sequence).ConfigureAwait(false);
        }

        await WriteCheckpointIfDueAsync(false, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Redelivers whatever has been in flight longer than the subscription's message timeout.</summary>
    /// <returns>A task that completes when the expired events are redelivered or parked.</returns>
    public async Task ExpireAsync()
    {
        var toPark = new List<InFlight>();
        var toRedeliver = new List<InFlight>();
        TaskCompletionSource? arrived;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var flight in _inFlight.Values.Where(flight => flight.Deadline <= now).OrderBy(flight => GetKey(flight.Record)).ToList())
            {
                _inFlight.Remove(flight.Record.Id);
                ReleaseRoom(flight);
                Requeue(flight, toPark, toRedeliver);
            }

            arrived = QueueRetries(toRedeliver);
        }

        arrived?.TrySetResult();
        await ParkAllAsync(toPark, "Retry limit reached after the message timeout.").ConfigureAwait(false);
        await WriteCheckpointIfDueAsync(false, CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        _wakes.Writer.TryComplete();
        _live.Writer.TryComplete();
        try
        {
            await Task.WhenAll(_reader, _dispatcher, _drainer).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Stopping is the point; a delivery failure was already surfaced through Delivery.
        }

        List<SubscriptionConsumer> consumers;
        lock (_gate)
        {
            consumers = [.. _consumers];
            _consumers.Clear();
        }

        foreach (var consumer in consumers)
        {
            consumer.Outgoing.Writer.TryComplete();
        }

        await WriteCheckpointIfDueAsync(true, CancellationToken.None).ConfigureAwait(false);
        _stopping.Dispose();
        _draining.Dispose();
    }

    /// <summary>The number of a key's consumer under the pinned strategies: the same key, the same consumer, while the consumers are the same.</summary>
    private static int Hash(string key)
    {
        // FNV-1a over the key's bytes: the same in every process, which string hashing is not,
        // so two instances in turn pin a key the same way.
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(key))
        {
            hash = (hash ^ b) * 16777619u;
        }

        return (int)(hash & 0x7FFFFFFF);
    }

    private static long Later(long? known, long reached) => known is { } value ? Math.Max(value, reached) : reached;

    private StreamPosition? ToPosition(long? number) => number is { } value ? StreamPosition.From(value, _positionKind) : null;

    private long GetKey(EventRecord record) =>
        _byOrdinal
            ? record.RequireOrdinal()
            : _bySequence
                ? record.Sequence
                : record.Revision;

    private void MarkDone(long key)
    {
        _delivered[key] = true;
        _doneSinceWrite++;
        while (_delivered.Count > 0)
        {
            var first = _delivered.First();
            if (!first.Value)
            {
                break;
            }

            // A replayed message is done for the second time, below a checkpoint it once moved;
            // the checkpoint only ever advances.
            _delivered.Remove(first.Key);
            _checkpoint = Later(_checkpoint, first.Key);
        }

        AdvanceOverScanned();
    }

    /// <summary>
    /// A stretch of <c>$all</c> the subscription's filter kept nothing of, examined up to a position:
    /// done as a whole, the moment nothing delivered before it is still undone. Under the lock.
    /// </summary>
    private void MarkScanned(long through)
    {
        _scannedThrough = Later(_scannedThrough, through);
        if (AdvanceOverScanned())
        {
            _doneSinceWrite++;
        }
    }

    /// <summary>Moves the checkpoint to the end of the stretch examined, once nothing undone lies below it. Under the lock.</summary>
    /// <returns>Whether the checkpoint moved.</returns>
    private bool AdvanceOverScanned()
    {
        if (_scannedThrough is not { } scanned
            || (_checkpoint is { } checkpoint && scanned <= checkpoint)
            || (_delivered.Count > 0 && _delivered.First().Key <= scanned))
        {
            return false;
        }

        _checkpoint = scanned;
        return true;
    }

    /// <summary>Gives a delivered event's slot back to its consumer, and lets the dispatcher know there is room. Under the lock.</summary>
    private void ReleaseRoom(InFlight flight)
    {
        var consumer = _consumers.Find(candidate => candidate.Id == flight.ConsumerId);
        if (consumer is null)
        {
            return;
        }

        consumer.InFlightCount--;
        var changed = _consumersChanged;
        _consumersChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        changed.TrySetResult();
    }

    private void Requeue(InFlight flight, List<InFlight> toPark, List<InFlight> toRedeliver)
    {
        if (flight.Attempts >= _definition.Settings.MaxRetryCount)
        {
            MarkDone(GetKey(flight.Record));
            toPark.Add(flight);
            return;
        }

        // Straight back, ahead of anything new, to whichever consumer the strategy picks then.
        toRedeliver.Add(flight with { Attempts = flight.Attempts + 1, ConsumerId = Guid.Empty, Deadline = default });
    }

    private async Task ParkAllAsync(List<InFlight> toPark, string reason)
    {
        foreach (var flight in toPark)
        {
            // Parking moves a message off the outbox in the same write, so one that came from
            // there and failed again is back where it was, with its new reason and count.
            var parked = await _subscriptions.ParkAsync(
                new SubscriptionParkedMessage(_definition.Id, flight.Record.Sequence, flight.Record.Revision, flight.Record.Ordinal, flight.Record.Id, reason, flight.Attempts, _time.GetUtcNow()),
                _owner,
                CancellationToken.None).ConfigureAwait(false);
            await RequireOwnedAsync(parked).ConfigureAwait(false);
        }
    }

    /// <summary>Takes a message off the outbox, as a fenced write.</summary>
    private async Task DequeueAsync(long sequence) =>
        await RequireOwnedAsync(await _subscriptions.DequeueAsync(_definition.Id, sequence, _owner, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);

    /// <summary>
    /// What a fenced write's answer means: refused, the lease is no longer this instance's, and
    /// every consumer is told who owns the subscription now, or that nobody does yet. Told once; a
    /// subscription already failed is not failed again.
    /// </summary>
    /// <param name="written">Whether the store took the write.</param>
    private async Task RequireOwnedAsync(bool written)
    {
        if (written)
        {
            return;
        }

        lock (_gate)
        {
            if (_failure is not null)
            {
                return;
            }
        }

        var holder = await _subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(_definition.Id), CancellationToken.None).ConfigureAwait(false);
        Fail(holder is null
            ? new PersistentSubscriptionOwnedElsewhereException(_definition.Stream, _definition.Name)
            : new PersistentSubscriptionOwnedElsewhereException(_definition.Stream, _definition.Name, holder.Owner, holder.Address));
    }

    private async Task WriteCheckpointIfDueAsync(bool force, CancellationToken cancellationToken)
    {
        long checkpoint;
        lock (_gate)
        {
            var settings = _definition.Settings;
            var elapsed = _time.GetUtcNow() - _lastWrite;
            var due = force
                || _doneSinceWrite >= settings.CheckpointUpperBound
                || (elapsed >= settings.CheckpointAfter && _doneSinceWrite >= settings.CheckpointLowerBound);
            if (!due || _checkpoint is not { } current || (_written is { } written && current <= written))
            {
                return;
            }

            checkpoint = current;
            _written = checkpoint;
            _doneSinceWrite = 0;
            _lastWrite = _time.GetUtcNow();
        }

        await RequireOwnedAsync(await _subscriptions.SaveCheckpointAsync(_definition.Id, StreamPosition.From(checkpoint, _positionKind), _owner, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>Ends every consumer's deliveries when the reader or the dispatcher fails, with the cause.</summary>
    private async Task WatchAsync()
    {
        try
        {
            // The dispatcher ends without a failure when the live buffer is completed, which a
            // failing reader does on its way out, and the dispatcher can be seen to have ended
            // before the reader is seen to have failed. The reader's own end says why, so it
            // is waited for as well.
            await Task.WhenAny(_reader, _dispatcher).Unwrap().ConfigureAwait(false);
            await _reader.ConfigureAwait(false);
        }
        catch (Exception cause) when (!_stopping.IsCancellationRequested)
        {
            Fail(cause);
            throw;
        }
    }

    /// <summary>Reads the stream from where the subscription stands into the live buffer, after the outbox has been queued.</summary>
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await DrainOutboxAsync(cancellationToken).ConfigureAwait(false);
            var from = _from ?? await GetStreamNextAsync(cancellationToken).ConfigureAwait(false);
            await foreach (var item in new CatchUpSubscription(_store, _tail, _router, _stream, from, _definition.Settings.BufferSize, _definition.GetPositionKind(), _definition.Settings.Filter).ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                await _live.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _live.Writer.TryComplete();
        }
    }

    /// <summary>
    /// Hands each event to the consumer the strategy picks, retries first, then the live buffer:
    /// the reference's order. No event is taken until a consumer has room for it, so a retry
    /// queued while every consumer is full still goes ahead of the next event of the stream;
    /// and an event taken for a consumer that then leaves, or that is full when another joins,
    /// goes back where it came from, so what a leaving consumer held goes out first. A live
    /// event taken while its own consumer is full goes back too when a retry is queued: a retry
    /// is ahead of every event not yet sent, whether the dispatcher had taken it or not.
    /// </summary>
    private async Task DispatchAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await WaitForRoomAsync(cancellationToken).ConfigureAwait(false);
            var (next, retry) = await NextAsync(cancellationToken).ConfigureAwait(false);
            if (next is null)
            {
                return;
            }

            var consumer = await ChooseAsync(next.Record, retry, cancellationToken).ConfigureAwait(false);
            if (consumer is null)
            {
                Unget(next, retry);
                continue;
            }

            await SendAsync(next, consumer, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until a consumer has room for one more event: the single one, under that strategy, else any.</summary>
    private async Task WaitForRoomAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                var room = _definition.Settings.ConsumerStrategy == ConsumerStrategy.DispatchToSingle
                    ? _consumers.Count > 0 && _consumers[0].HasRoom
                    : _consumers.Exists(consumer => consumer.HasRoom);
                if (room)
                {
                    return;
                }

                changed = _consumersChanged.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Puts an event that could not be sent back where it was taken from: a retry at the head of the retries, a live event ahead of the live buffer.</summary>
    private void Unget(InFlight flight, bool retry)
    {
        lock (_gate)
        {
            if (retry)
            {
                var retries = _retries.ToList();
                _retries.Clear();
                _retries.Enqueue(flight);
                foreach (var queued in retries)
                {
                    _retries.Enqueue(queued);
                }

                _queued.Add(flight.Record.Id);
            }
            else
            {
                _heldLive = flight;
            }
        }
    }

    /// <summary>
    /// The next event to send, and whether it is a retry: a queued retry if there is one, else the
    /// next live event. The choice is made under the lock from what is queued at that moment,
    /// never from which arrival ended the wait: a retry queued while the live buffer was being
    /// waited on goes ahead of the live event that filled it, however the two wake-ups were
    /// scheduled.
    /// </summary>
    private async Task<(InFlight? Flight, bool Retry)> NextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task arrived;
            var scanned = false;
            lock (_gate)
            {
                arrived = _retryArrived.Task;
                if (_retries.TryDequeue(out var retry))
                {
                    _queued.Remove(retry.Record.Id);
                    return (retry, true);
                }

                if (_heldLive is { } held)
                {
                    _heldLive = null;
                    return (held, false);
                }

                if (_live.Reader.TryRead(out var item))
                {
                    if (item is CatchUpSubscriptionMessage.Recorded recorded)
                    {
                        return (new InFlight(recorded.Record, 0, default, false, Guid.Empty), false);
                    }

                    // A checkpoint over a stretch the subscription examined with nothing for the
                    // subscription, read after every event before it was taken: done as a whole, and
                    // written when that makes a write due, since no acknowledgement may follow
                    // for a long time.
                    if (item is CatchUpSubscriptionMessage.Checkpoint checkpoint)
                    {
                        MarkScanned(checkpoint.Position.Value);
                        scanned = true;
                    }
                }
            }

            if (scanned)
            {
                await WriteCheckpointIfDueAsync(false, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var live = _live.Reader.WaitToReadAsync(cancellationToken).AsTask();
            if (await Task.WhenAny(live, arrived).ConfigureAwait(false) == live && !await live.ConfigureAwait(false))
            {
                return (null, false);
            }
        }
    }

    /// <summary>
    /// The consumer an event goes to, by the subscription's strategy, once it has room. In turn that is
    /// one with room; a pinned stream's consumer may be full, and then the dispatcher holds the
    /// event until it has room, since going to another consumer is what would break the order
    /// the strategy is there to keep. When the consumers change meanwhile, the answer is none:
    /// the choice is to be made again, after what a leaving consumer held. It is none too for
    /// a live event when a retry is queued, before the choice or while the event waits: the
    /// retry is chosen for first, so which goes out first never depends on whether the
    /// dispatcher had the live event in hand when the retry came.
    /// </summary>
    private async Task<SubscriptionConsumer?> ChooseAsync(EventRecord record, bool retry, CancellationToken cancellationToken)
    {
        int membership;
        lock (_gate)
        {
            membership = _membership;
        }

        while (true)
        {
            Task changed;
            Task arrived;
            lock (_gate)
            {
                if (_membership != membership || (!retry && _retries.Count > 0))
                {
                    return null;
                }

                if (_consumers.Count > 0)
                {
                    var chosen = _definition.Settings.ConsumerStrategy switch
                    {
                        ConsumerStrategy.DispatchToSingle => _consumers[0].HasRoom ? _consumers[0] : null,
                        ConsumerStrategy.Pinned => _consumers[Hash(record.Stream) % _consumers.Count] is { HasRoom: true } pinned ? pinned : null,
                        ConsumerStrategy.PinnedByCorrelation => _consumers[Hash(record.GetPinKey()) % _consumers.Count] is { HasRoom: true } pinned ? pinned : null,
                        _ => NextWithRoom(),
                    };
                    if (chosen is not null)
                    {
                        chosen.InFlightCount++;
                        return chosen;
                    }
                }

                changed = _consumersChanged.Task;
                arrived = _retryArrived.Task;
            }

            // A retry in hand waits for room alone: the retries behind it keep their order.
            await (retry ? changed : Task.WhenAny(changed, arrived)).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Round robin: the next consumer in turn that has room, or none. Under the lock.</summary>
    private SubscriptionConsumer? NextWithRoom()
    {
        for (var looked = 0; looked < _consumers.Count; looked++)
        {
            var candidate = _consumers[_roundRobin % _consumers.Count];
            _roundRobin = (_roundRobin + 1) % _consumers.Count;
            if (candidate.HasRoom)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Queues retries together and then lets the dispatcher know: queued one at a time, a live
    /// event could go out between two of them, after the first and ahead of the rest.
    /// </summary>
    private void EnqueueRetries(IEnumerable<InFlight> flights)
    {
        TaskCompletionSource? arrived;
        lock (_gate)
        {
            arrived = QueueRetries(flights);
        }

        arrived?.TrySetResult();
    }

    /// <summary>Queues retries in the order given. Under the lock; the caller completes what this returns once it has let the lock go.</summary>
    /// <returns>The wake-up the dispatcher waits on, to be completed; none when nothing was queued.</returns>
    private TaskCompletionSource? QueueRetries(IEnumerable<InFlight> flights)
    {
        var any = false;
        foreach (var flight in flights)
        {
            _retries.Enqueue(flight);
            _queued.Add(flight.Record.Id);
            any = true;
        }

        if (!any)
        {
            return null;
        }

        var arrived = _retryArrived;
        _retryArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return arrived;
    }

    /// <summary>Looks at the outbox on every wake, so a replay reaches a connected consumer at once.</summary>
    private async Task DrainOnWakeAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _wakes.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _wakes.Reader.TryRead(out _);
                await DrainOutboxAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    /// <summary>
    /// Queues what is due on the outbox as retries, one drain at a time. A message already in
    /// flight or already queued is left alone: it is on the outbox until it is done, and a wake in
    /// the meantime must not deliver it twice. A message whose event is gone leaves the outbox.
    /// </summary>
    private async Task DrainOutboxAsync(CancellationToken cancellationToken)
    {
        await _draining.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var due = await _subscriptions.DueAsync(_definition.Id, _time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            var replayed = new List<InFlight>();
            foreach (var message in due)
            {
                lock (_gate)
                {
                    if (_inFlight.ContainsKey(message.EventId) || _queued.Contains(message.EventId))
                    {
                        continue;
                    }
                }

                var record = await ReadOneAsync(message, cancellationToken).ConfigureAwait(false);
                if (record is null)
                {
                    await DequeueAsync(message.Sequence).ConfigureAwait(false);
                    continue;
                }

                replayed.Add(new InFlight(record, message.Attempts, default, true, Guid.Empty));
            }

            // Read first and queued together, so the drain goes out as one run of retries, not
            // with live events between the reads.
            EnqueueRetries(replayed);
        }
        finally
        {
            _draining.Release();
        }
    }

    private async Task SendAsync(InFlight flight, SubscriptionConsumer consumer, CancellationToken cancellationToken)
    {
        var timed = flight with { Deadline = _time.GetUtcNow() + _definition.Settings.MessageTimeout, ConsumerId = consumer.Id };
        lock (_gate)
        {
            _inFlight[timed.Record.Id] = timed;
            _delivered.TryAdd(GetKey(timed.Record), false);
        }

        // A consumer that left between being chosen and being written to has its channel
        // completed; the event is then among those it left in flight, and goes back out.
        try
        {
            await consumer.Outgoing.Writer.WriteAsync(new PersistentSubscriptionMessage.Recorded(timed.Record, timed.Attempts), cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            Leave(consumer);
        }
    }

    /// <summary>Where a subscription from the end starts: after a plain stream's last revision or a virtual stream's last ordinal, and at the beginning of a stream that has none.</summary>
    private async Task<long> GetStreamNextAsync(CancellationToken cancellationToken)
    {
        if (_byOrdinal)
        {
            var range = await _store.GetOrdinalRangeAsync(_stream.Virtual, cancellationToken).ConfigureAwait(false);
            return range is null ? 0 : range.Last.Value + 1;
        }

        var page = await _store.ReadAsync(_definition.Stream, Direction.Forwards, long.MaxValue, 1, cancellationToken).ConfigureAwait(false);
        return page is null ? 0 : page.StreamRange.Last.Value + 1;
    }

    private async Task<EventRecord?> ReadOneAsync(SubscriptionOutboxMessage message, CancellationToken cancellationToken)
    {
        if (_byOrdinal)
        {
            if (message.Ordinal is not { } ordinal)
            {
                return null;
            }

            var page = await _store.ReadByOrdinalAsync(_stream.Virtual, Direction.Forwards, ordinal, 1, cancellationToken).ConfigureAwait(false);
            return page.Count == 1 && page[0].Ordinal == ordinal ? page[0] : null;
        }

        if (_stream.Shape == StreamShape.All)
        {
            var page = await _store.ReadAllAsync(Direction.Forwards, message.Sequence, message.Sequence, 1, cancellationToken).ConfigureAwait(false);
            return page.Count == 1 ? page[0] : null;
        }

        if (_stream.Shape == StreamShape.Virtual)
        {
            var page = await _store.ReadVirtualAsync(_stream.Virtual, Direction.Forwards, message.Sequence, message.Sequence, 1, cancellationToken).ConfigureAwait(false);
            return page.Count == 1 ? page[0] : null;
        }

        var slice = await _store.ReadAsync(_definition.Stream, Direction.Forwards, message.Revision, 1, cancellationToken).ConfigureAwait(false);
        return slice is { Events.Count: 1 } && slice.Events[0].Revision == message.Revision ? slice.Events[0] : null;
    }

    /// <summary>A delivered event a consumer has not answered for yet, and which consumer.</summary>
    private sealed record InFlight(EventRecord Record, int Attempts, DateTimeOffset Deadline, bool FromOutbox, Guid ConsumerId);
}
