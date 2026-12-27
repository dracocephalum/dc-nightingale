using Dracocephalum.Nightingale.Server.Auth;

namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// Manages persistent subscriptions, for whichever transport carries the request: creating,
/// changing and deleting one, saying how it stands, replaying, skipping and listing what it has
/// parked, and connecting a consumer to one. A call that manages one is allowed as managing the
/// streams of its tenant, and a consumer as writing to them: it moves a checkpoint. A refusal is one of the
/// shared exceptions; a request that is not well formed is an <see cref="ArgumentException"/>
/// that says what is wrong with it. What only the instance that runs a subscription can do or
/// say is refused elsewhere with <see cref="PersistentSubscriptionOwnedElsewhereException"/>,
/// which names where that is.
/// </summary>
/// <param name="call">The call the manager serves, which is asked whether it may and says which tenant it works in.</param>
/// <param name="stores">The backend's stores and tails, one per tenant.</param>
/// <param name="registry">The subscriptions live in this instance.</param>
/// <param name="routers">The routers a subscription on a plain stream takes its live events through, one per tenant.</param>
/// <param name="address">Where this instance is reached, written with every lease it takes.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class PersistentSubscriptionManager(CallContext call, ITenantStores stores, PersistentSubscriptionRegistry registry, StreamRouters routers, InstanceAddress address, TimeProvider timeProvider)
{
    /// <summary>How long a subscription's lease lasts; it is renewed at a third of this.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);

    /// <summary>The most characters a persistent subscription's name has.</summary>
    public const int MaxNameLength = 250;

    /// <summary>How many parked or outbox messages a listing returns when the caller names no limit.</summary>
    public const int DefaultPageSize = 100;

    /// <summary>The most parked or outbox messages one listing returns.</summary>
    public const int MaxPageSize = 1000;

    /// <summary>How many delivered, unacknowledged events a consumer holds at once when it names no number.</summary>
    public const int DefaultConsumerBufferSize = 10;

    /// <summary>Refuses a name no persistent subscription has.</summary>
    /// <param name="name">The name as given.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentException">The name is blank or too long.</exception>
    public static string RequireName(string name) =>
        string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength
            ? throw new ArgumentException($"A persistent subscription name is 1 to {MaxNameLength} characters.")
            : name;

    // A create that finds a subscription there and then finds it gone creates it on the second turn.
    private const int CreateIfNotExistsAttempts = 2;

    /// <summary>Creates a persistent subscription, with no checkpoint.</summary>
    /// <param name="stream">The stream, <c>$all</c>, or a virtual stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="settings">The settings; where its start states no kind of position, the stream's own.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subscription as it was created.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A subscription with that name exists on the stream.</exception>
    /// <exception cref="OrdinalsNotEnabledException">The settings count in ordinals and the store has none.</exception>
    public async Task<PersistentSubscriptionDefinition> CreateAsync(string stream, string name, PersistentSubscriptionSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var definition = Define(stream, name, settings);
        await subscriptions.CreateAsync(definition, cancellationToken).ConfigureAwait(false);
        return definition;
    }

    /// <summary>
    /// Creates a persistent subscription where there is none of that name on the stream, and
    /// leaves the one that is there where its settings are the ones asked for: what code that
    /// sets its subscription up each time it starts calls. One there under other settings is
    /// refused and not changed, so a deployment whose settings have gone stale fails as it starts
    /// and never runs against a subscription it did not describe.
    /// </summary>
    /// <param name="stream">The stream, <c>$all</c>, or a virtual stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="settings">The settings; where its start states no kind of position, the stream's own for a new subscription, and any kind for one that is there.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when this call created the subscription; <see langword="false"/> when it was there, under these settings.</returns>
    /// <exception cref="PersistentSubscriptionExistsException">A subscription with that name exists on the stream under other settings, which the exception names.</exception>
    /// <exception cref="OrdinalsNotEnabledException">The settings count in ordinals and the store has none.</exception>
    public async Task<bool> CreateIfNotExistsAsync(string stream, string name, PersistentSubscriptionSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var definition = Define(stream, name, settings);

        // The create is what decides, since the store refuses a second subscription of the name:
        // a read first could find none and lose to another caller's create. A subscription
        // deleted between the refusal and the read is created on the second turn.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await subscriptions.CreateAsync(definition, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (PersistentSubscriptionExistsException) when (attempt < CreateIfNotExistsAttempts)
            {
                if (await subscriptions.GetAsync(definition.Stream, definition.Name, cancellationToken).ConfigureAwait(false) is { } existing)
                {
                    var differing = PersistentSubscriptionSettingsDifference.Find(settings, existing.Settings);
                    return differing.Count == 0 ? false : throw new PersistentSubscriptionExistsException(existing.Stream, existing.Name, differing);
                }
            }
        }
    }

    // The subscription a create asks for, checked: its stream takes one, its name and settings
    // are in range, and its filter and kind of position are ones the stream has.
    private PersistentSubscriptionDefinition Define(string stream, string name, PersistentSubscriptionSettings settings)
    {
        var described = StreamDescriptor.Parse(stream).Require(StreamOperation.PersistentSubscription);
        RequireName(name);
        Validate(settings);

        // The filter and the kind of position the subscription's numbers are in are the subscription's for life,
        // so each is checked once, here, the way a read checks it, and the kind is kept with the
        // start: the stream's own where none was stated.
        if (settings.Filter is not null)
        {
            described.Require(StreamOperation.Filter);
        }

        var kind = described.ResolvePositionKind(settings.Start.Kind);
        if (kind == StreamPositionKind.Ordinal && !stores.GetStreams(TenantScope.Default).OrdinalsEnabled)
        {
            throw new OrdinalsNotEnabledException(described.Name);
        }

        return new PersistentSubscriptionDefinition(described.Name, name, settings with { Start = settings.Start.ToKind(kind) });
    }

    /// <summary>
    /// Changes a persistent subscription's settings, and ends the calls of the consumers connected
    /// to it here, which were delivered to under the old ones.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="change">What to change; what it leaves unset keeps its value.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings as they now are, all of them.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">Another instance runs the subscription; the change is made there.</exception>
    /// <exception cref="ArgumentException">The change touches what is fixed when a subscription is created, or leaves a setting out of range.</exception>
    public async Task<PersistentSubscriptionSettings> UpdateAsync(string stream, string name, PersistentSubscriptionSettingsChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);

        // A running subscription has its settings in memory and a consumer delivered to under them, so
        // the change is made where it runs: refused with the owner's address, and the client
        // repeats it there, where the consumer's call can be ended.
        await RequireNotOwnedElsewhereAsync(subscriptions, definition, cancellationToken).ConfigureAwait(false);

        // Where a subscription starts and how it counts say what its checkpoint means; they are not
        // changed under one.
        var current = definition.Settings;
        if (change.Start is { } start && !start.Matches(current.Start))
        {
            throw new ArgumentException("Where a persistent subscription starts is fixed when it is created; delete the persistent subscription and create it again to start elsewhere.");
        }

        if (change.PositionKind != StreamPositionKind.Any && change.PositionKind != current.Start.Kind)
        {
            throw new ArgumentException("A persistent subscription's numbering is fixed when it is created; a consumer that wants the other numbering creates another persistent subscription.");
        }

        if (change.HasFilter)
        {
            throw new ArgumentException("A persistent subscription's filter is fixed when it is created, since its checkpoint means what the filter kept; a consumer that wants another filter creates another persistent subscription.");
        }

        var settings = current with
        {
            MessageTimeout = change.MessageTimeout ?? current.MessageTimeout,
            MaxRetryCount = change.MaxRetryCount ?? current.MaxRetryCount,
            CheckpointUpperBound = change.CheckpointUpperBound ?? current.CheckpointUpperBound,
            CheckpointAfter = change.CheckpointAfter ?? current.CheckpointAfter,
            CheckpointLowerBound = change.CheckpointLowerBound ?? current.CheckpointLowerBound,
            BufferSize = change.BufferSize ?? current.BufferSize,
            MaxSubscriberCount = change.MaxSubscriberCount ?? current.MaxSubscriberCount,
            ConsumerStrategy = change.ConsumerStrategy ?? current.ConsumerStrategy,
        };
        Validate(settings);

        if (!await subscriptions.UpdateSettingsAsync(definition.Id, settings, cancellationToken).ConfigureAwait(false))
        {
            throw new PersistentSubscriptionNotFoundException(definition.Stream, definition.Name);
        }

        // The consumers connected here were delivered to under the old settings; their calls
        // end and they connect again under the new ones.
        registry.Stop(definition.Id, new PersistentSubscriptionUpdatedException(definition.Stream, definition.Name));
        return settings;
    }

    /// <summary>Deletes a persistent subscription, its checkpoint, its parked messages and its outbox.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the subscription is gone.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    public async Task DeleteAsync(string stream, string name, CancellationToken cancellationToken)
    {
        if (!await DeleteIfExistsAsync(stream, name, cancellationToken).ConfigureAwait(false))
        {
            throw new PersistentSubscriptionNotFoundException(StreamDescriptor.Parse(stream).Name, name);
        }
    }

    /// <summary>
    /// Deletes a persistent subscription where there is one, with its checkpoint, its parked
    /// messages and its outbox: what code that tears its subscription down, and may run more
    /// than once, calls.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when this call deleted the subscription; <see langword="false"/> when there was none.</returns>
    public async Task<bool> DeleteIfExistsAsync(string stream, string name, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var described = StreamDescriptor.Parse(stream).Require(StreamOperation.PersistentSubscription);
        return await subscriptions.DeleteAsync(described.Name, RequireName(name), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Says how a persistent subscription stands: what the store holds, where its stream ends, and what the running subscription adds when it runs here.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The description.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">Another instance runs the subscription and says where it is reached; the question goes there.</exception>
    public async Task<PersistentSubscriptionDescription> DescribeAsync(string stream, string name, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var described = StreamDescriptor.Parse(stream).Require(StreamOperation.PersistentSubscription);
        var summary = await subscriptions.DescribeAsync(described.Name, RequireName(name), cancellationToken).ConfigureAwait(false)
            ?? throw new PersistentSubscriptionNotFoundException(described.Name, name);
        var definition = summary.Definition;

        // What a running subscription has outstanding is known only where it runs, so the question goes
        // there: refused with the owner's address, and the client repeats it there. An owner that
        // advertises no address cannot be gone to, and a subscription nobody runs has nothing more to
        // say, so both are answered here with what the store holds.
        if (!IsHeldHere(summary.Holder) && summary.Holder is { Address: not null } elsewhere)
        {
            throw new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name, elsewhere.Owner, elsewhere.Address);
        }

        // Asked where the subscription runs, it says how it stands now; asked elsewhere with nowhere to
        // send the client, what it last wrote to its row is the answer, already in the summary.
        var last = await GetLastKnownAsync(definition, cancellationToken).ConfigureAwait(false);
        return Describe(summary) with { LastKnownPosition = last };
    }

    /// <summary>Lists the persistent subscriptions, ordered by stream and then by name.</summary>
    /// <param name="stream">The stream whose subscriptions are listed, or <see langword="null"/> for every subscription.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Each subscription as the store has it; one this instance runs, as it stands now. Where a stream ends is not looked up.</returns>
    public async Task<IReadOnlyList<PersistentSubscriptionDescription>> ListAsync(string? stream, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var named = stream is null ? null : StreamDescriptor.Parse(stream).Require(StreamOperation.PersistentSubscription).Name;

        // A subscription this instance runs is asked directly, which costs nothing and is as of
        // now; the others are as their rows have them.
        return [.. (await subscriptions.ListAsync(named, cancellationToken).ConfigureAwait(false)).Select(Describe)];
    }

    /// <summary>
    /// Moves parked messages to the outbox, to be delivered again: all of the subscription's, the
    /// one at a position, or every one before a position. A consumer connected here gets them at
    /// once; with none anywhere, they are delivered at the next connection.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The position of the one message, or <see langword="null"/>. Its kind must be the subscription's; one of no stated kind is of the subscription's.</param>
    /// <param name="before">The position the messages are before, under the same rule, or <see langword="null"/>; with neither, all are moved.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages are on the outbox as a result.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">Another instance runs the subscription; its consumer is woken there.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at the position.</exception>
    public async Task<int> ReplayParkedAsync(string stream, string name, StreamPosition? position, StreamPosition? before, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        RequireOneAtMost(position, before);
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);
        var wanted = RequireKind(definition, position);
        var below = RequireKind(definition, before);

        // A running subscription's consumer is woken by the instance that runs it, so a replay goes
        // there: refused with the owner's address, and the client repeats it there. With no
        // consumer anywhere, the move is done here and delivered at the next connection.
        await RequireNotOwnedElsewhereAsync(subscriptions, definition, cancellationToken).ConfigureAwait(false);

        var replayed = below is { } bound
            ? await subscriptions.ReplayBeforeAsync(definition.Id, bound, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false)
            : await subscriptions.ReplayAsync(definition.Id, wanted, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (wanted is { } missing && replayed == 0)
        {
            throw new ParkedMessageNotFoundException(definition.Stream, definition.Name, missing);
        }

        // A consumer connected here gets the outbox at once; one connected elsewhere, or none,
        // gets it at its next connection.
        registry.Wake(definition.Id);
        return replayed;
    }

    /// <summary>Removes parked messages for good: all of the subscription's, the one at a position, or every one before a position.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The position of the one message, or <see langword="null"/>. Its kind must be the subscription's; one of no stated kind is of the subscription's.</param>
    /// <param name="before">The position the messages are before, under the same rule, or <see langword="null"/>; with neither, all are removed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many messages were removed.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="ParkedMessageNotFoundException">No parked message at the position.</exception>
    public async Task<int> SkipParkedAsync(string stream, string name, StreamPosition? position, StreamPosition? before, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        RequireOneAtMost(position, before);

        // Parked messages are rows and no running subscription holds them in memory, so any instance
        // removes them; there is no consumer to wake and nowhere to send the caller.
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);
        var wanted = RequireKind(definition, position);
        var skipped = await subscriptions.SkipAsync(definition.Id, wanted, RequireKind(definition, before), cancellationToken).ConfigureAwait(false);
        if (wanted is { } missing && skipped == 0)
        {
            throw new ParkedMessageNotFoundException(definition.Stream, definition.Name, missing);
        }

        return skipped;
    }

    /// <summary>Lists a persistent subscription's parked messages in the order of their positions, a page at a time.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="after">Only messages after this position, or <see langword="null"/> from the first. Its kind must be the subscription's; one of no stated kind is of the subscription's.</param>
    /// <param name="limit">The most messages to return; zero or less for <see cref="DefaultPageSize"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page, and the kind of position it is ordered by.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="ArgumentException">The kind is not the subscription's, or the limit is above <see cref="MaxPageSize"/>.</exception>
    public async Task<PersistentSubscriptionMessagePage<SubscriptionParkedMessage>> ListParkedAsync(string stream, string name, StreamPosition? after, int limit, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);
        return new(definition.GetPositionKind(), await subscriptions.ListParkedAsync(definition.Id, GetPageStart(definition, after), ClampLimit(limit), cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Lists the messages on a persistent subscription's outbox the same way.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="after">Only messages after this position, or <see langword="null"/> from the first. Its kind must be the subscription's; one of no stated kind is of the subscription's.</param>
    /// <param name="limit">The most messages to return; zero or less for <see cref="DefaultPageSize"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page, and the kind of position it is ordered by.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No such subscription.</exception>
    /// <exception cref="ArgumentException">The kind is not the subscription's, or the limit is above <see cref="MaxPageSize"/>.</exception>
    public async Task<PersistentSubscriptionMessagePage<SubscriptionOutboxMessage>> ListOutboxAsync(string stream, string name, StreamPosition? after, int limit, CancellationToken cancellationToken)
    {
        var subscriptions = await AuthorizeAsync(cancellationToken).ConfigureAwait(false);
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);
        return new(definition.GetPositionKind(), await subscriptions.ListOutboxAsync(definition.Id, GetPageStart(definition, after), ClampLimit(limit), cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The subscription two names find, known from here on by the names in its own row. Which names are
    /// the same subscription is the store's to say, under whatever collation it has: a case-insensitive
    /// database answers "Billing" with the subscription created as "billing".
    /// </summary>
    private static async Task<PersistentSubscriptionDefinition> GetDefinitionAsync(IPersistentSubscriptionRepository subscriptions, string stream, string name, CancellationToken cancellationToken)
    {
        var described = StreamDescriptor.Parse(stream).Require(StreamOperation.PersistentSubscription);
        return await subscriptions.GetAsync(described.Name, RequireName(name), cancellationToken).ConfigureAwait(false)
            ?? throw new PersistentSubscriptionNotFoundException(described.Name, name);
    }

    // A caller's position as one of the subscription's kind, which its stated kind has to be: none
    // stated is the subscription's, and another is refused, so that a number of one kind is never
    // read as another.
    private static StreamPosition? RequireKind(PersistentSubscriptionDefinition definition, StreamPosition? stated)
    {
        if (stated is not { } position)
        {
            return null;
        }

        var kind = definition.GetPositionKind();
        return position.Kind == StreamPositionKind.Any || position.Kind == kind
            ? position.ToKind(kind)
            : throw new ArgumentException($"The persistent subscription '{definition.Name}' on '{definition.Stream}' counts in positions of the kind {kind}, not {position.Kind}.");
    }

    // Where a page of messages starts: after the position the caller had reached, or at the start
    // of the subscription's kind of position.
    private static StreamPosition GetPageStart(PersistentSubscriptionDefinition definition, StreamPosition? after) =>
        RequireKind(definition, after) is { } reached ? reached.Next() : StreamPosition.From(0, definition.GetPositionKind());

    private static void RequireOneAtMost(StreamPosition? position, StreamPosition? before)
    {
        if (position is not null && before is not null)
        {
            throw new ArgumentException("Parked messages are named by one position or as those before a position, not both.");
        }
    }

    /// <summary>The size of a page of messages: the default where none is asked, and never above the most.</summary>
    private static int ClampLimit(int asked) => asked switch
    {
        <= 0 => DefaultPageSize,
        > MaxPageSize => throw new ArgumentException($"A page holds at most {MaxPageSize} messages."),
        _ => asked,
    };

    /// <summary>
    /// Connects a consumer to a persistent subscription. The subscription runs once in this
    /// instance, shared by its consumers here: the first to connect starts it, under its lease,
    /// the others join it, and the last to leave stops it.
    /// </summary>
    /// <param name="stream">The stream, <c>$all</c>, or a virtual stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="bufferSize">How many delivered, unacknowledged events the consumer holds at once; <see langword="null"/> for <see cref="DefaultConsumerBufferSize"/>.</param>
    /// <param name="cancellationToken">A token to cancel the connecting; the connection, once made, is ended by disposing it.</param>
    /// <returns>The connection; dispose it when the consumer leaves.</returns>
    /// <exception cref="PersistentSubscriptionNotFoundException">No subscription with that name is on the stream.</exception>
    /// <exception cref="OrdinalSequencerException">The subscription counts in ordinals, and the sequence is not being numbered.</exception>
    /// <exception cref="ConsumerLimitReachedException">The subscription has as many consumers here as it allows.</exception>
    /// <exception cref="PersistentSubscriptionOwnedElsewhereException">Another instance runs the subscription.</exception>
    public async Task<PersistentSubscriptionConnection> ConnectAsync(string stream, string name, int? bufferSize, CancellationToken cancellationToken)
    {
        var room = bufferSize ?? DefaultConsumerBufferSize;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(room, nameof(bufferSize));
        var subscriptions = stores.GetPersistentSubscriptions(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));

        // Which names are the same subscription is the store's to say, under whatever collation it has:
        // a case-insensitive database answers "Billing" with the subscription created as "billing". From
        // here on the subscription is its id, which the registry, the lease, the parked rows and the
        // outbox go by, and its names are the ones in its own row.
        var definition = await GetDefinitionAsync(subscriptions, stream, name, cancellationToken).ConfigureAwait(false);

        // A subscription numbered by ordinal delivers nothing while its sequence is not numbered: refused
        // with the reason, as a subscription by ordinal is. One that stops later ends its
        // consumers with the reason through the subscription's own failure.
        if (definition.GetPositionKind() == StreamPositionKind.Ordinal && stores.GetTail(TenantScope.OfStoreTenant(definition.TenantId)).NumberingStopped is { } stopped)
        {
            throw stopped;
        }

        var seat = await registry.JoinAsync(definition.Id, definition.Settings.MaxSubscriberCount, cancellationToken).ConfigureAwait(false)
            ?? throw new ConsumerLimitReachedException(definition.Stream, definition.Name, definition.Settings.MaxSubscriberCount);
        SubscriptionConsumer? consumer = null;
        try
        {
            PersistentSubscriptionHost host;
            if (seat.First)
            {
                try
                {
                    host = await StartAsync(definition, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception cause)
                {
                    seat.Failed(cause);
                    throw;
                }

                seat.Started(host);
            }
            else
            {
                host = await seat.Host.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var runtime = host.Runtime;
            var joined = consumer = runtime.Join(room, call.Peer);

            // Written now, so a listing shows the consumer as soon as it is connected, and again
            // with every renewal of the lease. Refused, the lease is no longer this instance's,
            // and the keeper's next renewal ends the connection with who owns the subscription.
            _ = await GetPersistentSubscriptions(definition).SaveLiveAsync(definition.Id, runtime.Describe(), registry.InstanceId, cancellationToken).ConfigureAwait(false);
            return new PersistentSubscriptionConnection(runtime, joined, () => LeaveAsync(seat, joined));
        }
        catch
        {
            await LeaveAsync(seat, consumer).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Starts a subscription in this instance, under its lease.</summary>
    private async Task<PersistentSubscriptionHost> StartAsync(PersistentSubscriptionDefinition definition, CancellationToken cancellationToken)
    {
        // Refused with the owner's address: the client goes there itself, the way the reference
        // client follows a not-leader answer.
        var tenant = TenantScope.OfStoreTenant(definition.TenantId);
        var lease = PersistentSubscriptionDefinition.GetLeaseName(definition.Id);
        var owner = await GetPersistentSubscriptions(definition).AcquireLeaseAsync(lease, registry.InstanceId, address.Current, LeaseDuration, cancellationToken).ConfigureAwait(false);
        if (owner is not null)
        {
            throw new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name, owner.Owner, owner.Address);
        }

        // The stores of the subscription's own tenant; the call that starts it may be another tenant's admin.
        var runtime = new PersistentSubscriptionRuntime(stores.GetStreams(tenant), stores.GetTail(tenant), routers.For(tenant), GetPersistentSubscriptions(definition), registry.InstanceId, timeProvider, definition);
        return new PersistentSubscriptionHost(definition, runtime, (live, token) => KeepAsync(live, definition, lease, token));
    }

    /// <summary>Renews the lease, redelivers what timed out and writes how the subscription stands, on a cadence tied to the message timeout.</summary>
    private async Task KeepAsync(PersistentSubscriptionRuntime live, PersistentSubscriptionDefinition definition, string lease, CancellationToken cancellationToken)
    {
        var subscriptions = GetPersistentSubscriptions(definition);
        var interval = TimeSpan.FromTicks(Math.Min(definition.Settings.MessageTimeout.Ticks / 2, LeaseDuration.Ticks / 3));
        while (true)
        {
            await Task.Delay(interval, timeProvider, cancellationToken).ConfigureAwait(false);
            var owner = await subscriptions.AcquireLeaseAsync(lease, registry.InstanceId, address.Current, LeaseDuration, cancellationToken).ConfigureAwait(false);
            if (owner is not null)
            {
                throw new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name, owner.Owner, owner.Address);
            }

            await live.ExpireAsync().ConfigureAwait(false);
            if (!await subscriptions.SaveLiveAsync(definition.Id, live.Describe(), registry.InstanceId, cancellationToken).ConfigureAwait(false))
            {
                // Refused between two renewals: the lease changed hands under the write.
                throw await subscriptions.LeaseHolderAsync(lease, cancellationToken).ConfigureAwait(false) is { } holder
                    ? new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name, holder.Owner, holder.Address)
                    : new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name);
            }
        }
    }

    /// <summary>Gives a consumer's place back, and stops the subscription here when it was the last.</summary>
    private async ValueTask LeaveAsync(PersistentSubscriptionSeat seat, SubscriptionConsumer? consumer)
    {
        if (consumer is not null && seat.Host.IsCompletedSuccessfully)
        {
            seat.Host.Result.Runtime.Leave(consumer);
        }

        if (!registry.Leave(seat))
        {
            return;
        }

        try
        {
            if (seat.Host.IsCompletedSuccessfully)
            {
                await StopAsync(seat.Host.Result).ConfigureAwait(false);
            }
        }
        finally
        {
            registry.Closed(seat);
        }
    }

    /// <summary>Stops a subscription in this instance: its last consumer has left.</summary>
    private async Task StopAsync(PersistentSubscriptionHost host)
    {
        try
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            // Cleared before the lease goes, so the row never says a consumer is connected under
            // no lease; an instance that dies first leaves it, and readers go by the lease.
            var subscriptions = GetPersistentSubscriptions(host.Definition);
            _ = await subscriptions.SaveLiveAsync(host.Definition.Id, null, registry.InstanceId, CancellationToken.None).ConfigureAwait(false);
            await subscriptions.ReleaseLeaseAsync(PersistentSubscriptionDefinition.GetLeaseName(host.Definition.Id), registry.InstanceId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The subscription repository of a subscription's own tenant.</summary>
    private IPersistentSubscriptionRepository GetPersistentSubscriptions(PersistentSubscriptionDefinition definition) =>
        stores.GetPersistentSubscriptions(TenantScope.OfStoreTenant(definition.TenantId));

    private static void Validate(PersistentSubscriptionSettings settings)
    {
        try
        {
            settings.Validate();
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new ArgumentException($"Persistent subscription settings: {exception.ParamName} is out of range.", exception);
        }
    }

    /// <summary>Authorizes the call to manage its tenant's streams, and gives the tenant's subscription repository.</summary>
    private async Task<IPersistentSubscriptionRepository> AuthorizeAsync(CancellationToken cancellationToken) =>
        stores.GetPersistentSubscriptions(await call.AuthorizeAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false));

    private bool IsHeldHere(LeaseHolder? holder) =>
        holder is not null && string.Equals(holder.Owner, registry.InstanceId, StringComparison.Ordinal);

    private async Task RequireNotOwnedElsewhereAsync(IPersistentSubscriptionRepository subscriptions, PersistentSubscriptionDefinition definition, CancellationToken cancellationToken)
    {
        var holder = await subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), cancellationToken).ConfigureAwait(false);
        if (holder is not null && !IsHeldHere(holder))
        {
            throw new PersistentSubscriptionOwnedElsewhereException(definition.Stream, definition.Name, holder.Owner, holder.Address);
        }
    }

    /// <summary>A subscription as the store has it, or as it stands now where this instance runs it.</summary>
    private PersistentSubscriptionDescription Describe(PersistentSubscriptionSummary summary) =>
        IsHeldHere(summary.Holder) && registry.Describe(summary.Definition.Id) is { } live
            ? new(summary with { Live = live }, IsLiveFromOwner: true)
            : new(summary, IsLiveFromOwner: false);

    /// <summary>
    /// The last number of the subscription's stream, in the subscription's numbering: an ordinal under ordinal
    /// numbering, a position for <c>$all</c> or a virtual stream, a revision for a plain stream.
    /// </summary>
    private async Task<StreamPosition?> GetLastKnownAsync(PersistentSubscriptionDefinition definition, CancellationToken cancellationToken)
    {
        // The stores of the subscription's own tenant; the call may be another tenant's admin.
        var tenant = TenantScope.OfStoreTenant(definition.TenantId);
        var store = stores.GetStreams(tenant);
        var tail = stores.GetTail(tenant);
        var stream = StreamDescriptor.Parse(definition.Stream);
        if (stream.Shape == StreamShape.Virtual)
        {
            var head = definition.GetPositionKind() == StreamPositionKind.Ordinal
                ? await store.GetOrdinalRangeAsync(stream.Virtual, cancellationToken).ConfigureAwait(false)
                : await store.GetVirtualStreamRangeAsync(stream.Virtual, tail.Head, cancellationToken).ConfigureAwait(false);
            return head?.Last;
        }

        if (stream.Shape == StreamShape.All)
        {
            return tail.Head > 0 ? StreamPosition.Sequence.From(tail.Head) : null;
        }

        try
        {
            return (await store.ReadAsync(definition.Stream, Direction.Backwards, null, 1, cancellationToken).ConfigureAwait(false))?.StreamRange.Last;
        }
        catch (StreamDeletedException)
        {
            // A subscription outlives its stream; a deleted stream has no last number to report.
            return null;
        }
    }
}
