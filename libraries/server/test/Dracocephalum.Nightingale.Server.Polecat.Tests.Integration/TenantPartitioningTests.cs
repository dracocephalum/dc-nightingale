using System.Text;
using System.Text.Json.Nodes;

using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Sequencing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Polecat.Tests.Integration;

/// <summary>
/// A store partitioned by tenant, with ordinals: each tenant has a sequence of its own, so
/// positions restart per tenant, a tail of its own, which the server polls itself, and a
/// sequencer progress of its own. A gap in one tenant holds that tenant alone and is given up
/// after the store's threshold, on the real table. Every test uses a database of its own.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TenantPartitioningTests : IAsyncLifetime
{
    private static readonly VirtualStreamName Orders = new(VirtualStreamKind.Category, "orders");
    private readonly string _name = TestDatabases.NewName();
    private IHost? _host;

    public async ValueTask InitializeAsync()
    {
        _host = await TestDatabases.StartProvisionedHostAsync(_name, options =>
        {
            options.Store.Partitioning = PartitioningMode.Tenant;
            options.Store.AssignOrdinals = true;
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        await TestDatabases.DropAsync(_name);
    }

    [Fact]
    public async Task Tails_ShouldFollowEachTenantsOwnMarkOverPositionsThatRestartPerTenant()
    {
        // Arrange
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);

        // Act
        var first = await defaults.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event(), TestEvents.Event()], TestContext.Current.CancellationToken);
        var second = await acmes.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        var defaultHead = await ReachAsync(stores.GetTail(TenantScope.Default), first.Sequence);
        var acmeHead = await ReachAsync(stores.GetTail(acme), second.Sequence);
        var acmeAll = await acmes.ReadAllAsync(Direction.Forwards, 1, acmeHead, 10, TestContext.Current.CancellationToken);
        var wildcard = Should.Throw<ArgumentException>(() => stores.GetTail(TenantScope.AllTenants));

        // Assert: both tenants start at 1; each tail stops at its own tenant's last event.
        first.Sequence.ShouldBe(2);
        second.Sequence.ShouldBe(1);
        defaultHead.ShouldBe(2);
        acmeHead.ShouldBe(1);
        acmeAll.Select(record => record.Sequence).ShouldBe([1L]);
        acmeAll.Single().Stream.ShouldBe("orders-1");
        stores.SupportsAllTenants.ShouldBeFalse();
        wildcard.Message.ShouldContain("each tenant on its own");
        stores.GetTail(acme).ShouldBeSameAs(stores.GetTail(acme));
        stores.GetTail(acme).ShouldNotBeSameAs(stores.GetTail(TenantScope.Default));
    }

    [Fact]
    public async Task Tails_WhenARefusedAppendLeavesAGapInOneTenant_ShouldLetTheOtherAdvanceAndGiveTheGapUpAfterTheThreshold()
    {
        // Arrange: an append the database refuses inside the insert, an event type longer than
        // its column, has taken a number of the default tenant's sequence and never commits it,
        // so the next append lands one past the gap. A stale expected revision would not do: the
        // store refuses that before taking a number.
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);
        await defaults.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        await Should.ThrowAsync<ValueTooLongException>(async () => await defaults.AppendAsync("orders-1", StreamState.StreamRevision(0), [new EventData(Guid.NewGuid(), new string('x', 501), "{}"u8.ToArray())], TestContext.Current.CancellationToken));

        // Act
        var pastTheGap = await defaults.AppendAsync("orders-1", StreamState.StreamRevision(0), [TestEvents.Event()], TestContext.Current.CancellationToken);
        var theirs = await acmes.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        var acmeHead = await ReachAsync(stores.GetTail(acme), theirs.Sequence, TimeSpan.FromSeconds(5));
        var defaultHead = await ReachAsync(stores.GetTail(TenantScope.Default), pastTheGap.Sequence, StaleThresholdHorizon.DefaultThreshold + TimeSpan.FromSeconds(10));

        // Assert
        pastTheGap.Sequence.ShouldBe(3, "the refused append's number is gone");
        acmeHead.ShouldBe(1);
        defaultHead.ShouldBe(3);
    }

    [Fact]
    public async Task Tails_WhileAnotherTenantsTransactionStaysOpen_ShouldGiveAGapUpByTheirOwnPartitionsHorizon()
    {
        // Arrange: a transaction holds acme's partition open, as an append between its stream's
        // row and its commit; then a refused append leaves a gap in the default tenant's sequence.
        // The whole database's horizon would hold the default tenant's head until acme's
        // transaction ended; its own partition's does not. Both tenants append before it opens: a tenant's first append splits the tables'
        // partition functions, which waits on every open transaction on them.
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        await stores.GetStreams(acme).AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        var defaults = stores.GetStreams(TenantScope.Default);
        await defaults.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        await using var connection = new SqlConnection(TestDatabases.ConnectionStringFor(_name));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var hold = new SqlCommand("INSERT INTO dbo.pc_streams (tenant_id, id, tenant_ordinal, version) SELECT tenant_id, 'zz-held-1', ordinal, 1 FROM dbo.pc_tenant_partitions WHERE tenant_id = @tenant", connection, transaction))
        {
            hold.Parameters.AddWithValue("@tenant", acme.StoreTenantId);
            (await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        }

        await Should.ThrowAsync<ValueTooLongException>(async () => await defaults.AppendAsync("orders-1", StreamState.StreamRevision(0), [new EventData(Guid.NewGuid(), new string('x', 501), "{}"u8.ToArray())], TestContext.Current.CancellationToken));
        var pastTheGap = await defaults.AppendAsync("orders-1", StreamState.StreamRevision(0), [TestEvents.Event()], TestContext.Current.CancellationToken);

        // Act: well inside the store's threshold, which the best effort would wait out.
        var head = await ReachAsync(stores.GetTail(TenantScope.Default), pastTheGap.Sequence, TimeSpan.FromSeconds(2.5));

        // Assert
        _host!.Services.GetRequiredService<SequenceTails>().Strategy.ShouldNotBeNull().Kind.ShouldBe(HeadStrategyKind.PartitionHorizon);
        head.ShouldBe(pastTheGap.Sequence);
        connection.State.ShouldBe(System.Data.ConnectionState.Open, "acme's transaction is still open");
    }

    [Fact]
    public async Task Sequencer_ShouldNumberEachTenantsCategoryDenselyBehindItsOwnMark()
    {
        // Arrange
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);
        var mine = await defaults.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event(), TestEvents.Event()], TestContext.Current.CancellationToken);
        var theirs = await acmes.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        await NumberedAsync(stores.GetTail(TenantScope.Default), mine.Sequence);
        await NumberedAsync(stores.GetTail(acme), theirs.Sequence);

        // Act
        var mineByOrdinal = await defaults.ReadByOrdinalAsync(Orders, Direction.Forwards, 0, 10, TestContext.Current.CancellationToken);
        var theirsByOrdinal = await acmes.ReadByOrdinalAsync(Orders, Direction.Forwards, 0, 10, TestContext.Current.CancellationToken);

        // Assert: dense from zero in each tenant, over each tenant's own positions.
        mineByOrdinal.Select(record => record.Ordinal).ShouldBe([0L, 1L]);
        mineByOrdinal.Select(record => record.Sequence).ShouldBe([1L, 2L]);
        theirsByOrdinal.Select(record => record.Ordinal).ShouldBe([0L]);
        theirsByOrdinal.Select(record => record.Sequence).ShouldBe([1L]);
        (await acmes.GetOrdinalRangeAsync(Orders, TestContext.Current.CancellationToken)).ShouldBe(StreamRange.From(StreamPositionKind.Ordinal, 0, 0));
    }

    [Fact]
    public async Task Sequencer_ShouldLinkEachTenantsCorrelationToItsOwnEventsAtPositionsTheTenantsShare()
    {
        // Arrange: the same workflow id in two tenants, each beginning its own stream at position
        // 1 of its own sequence; a link names its event by tenant and position, and the read
        // fetches it in the tenant's partition.
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);
        var workflow = new VirtualStreamName(VirtualStreamKind.Correlation, "checkout-1");
        var mine = await defaults.AppendAsync("orders-1", StreamState.NoStream, [Correlated("checkout-1"), Correlated("checkout-1")], TestContext.Current.CancellationToken);
        var theirs = await acmes.AppendAsync("payments-1", StreamState.NoStream, [Correlated("checkout-1")], TestContext.Current.CancellationToken);
        await NumberedAsync(stores.GetTail(TenantScope.Default), mine.Sequence);
        await NumberedAsync(stores.GetTail(acme), theirs.Sequence);

        // Act
        var mineByOrdinal = await defaults.ReadByOrdinalAsync(workflow, Direction.Forwards, 0, 10, TestContext.Current.CancellationToken);
        var theirsByOrdinal = await acmes.ReadByOrdinalAsync(workflow, Direction.Forwards, 0, 10, TestContext.Current.CancellationToken);
        var theirListing = await acmes.ReadByOrdinalAsync(new VirtualStreamName(VirtualStreamKind.Streams, string.Empty), Direction.Forwards, 0, 10, TestContext.Current.CancellationToken);

        // Assert: dense from zero in each tenant, each read its own tenant's events.
        mineByOrdinal.Select(record => (record.Stream, record.Sequence, record.Ordinal)).ShouldBe([("orders-1", 1L, (long?)0), ("orders-1", 2L, 1)]);
        theirsByOrdinal.Select(record => (record.Stream, record.Sequence, record.Ordinal)).ShouldBe([("payments-1", 1L, (long?)0)]);
        theirListing.Select(record => record.Stream).ShouldBe(["payments-1"]);
    }

    [Fact]
    public async Task AppendToStreams_ShouldCheckAndReportEachTenantsOwnStreams()
    {
        // Arrange: the same names in two tenants; the ledger exists in the default tenant only.
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);
        await defaults.AppendAsync("ledger-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);
        await defaults.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event()], TestContext.Current.CancellationToken);

        // Act: in acme the ledger has no events and orders-1 does not exist.
        var refused = await Should.ThrowAsync<StreamConflictsException>(() => acmes.AppendToStreamsAsync(
            [new StreamAppend.OfEvents("orders-1", StreamState.StreamRevision(0), [TestEvents.Event()])],
            [new StreamCheck("ledger-1", StreamState.StreamExists)],
            TestContext.Current.CancellationToken));
        var written = await acmes.AppendToStreamsAsync(
            [new StreamAppend.OfEvents("orders-1", StreamState.NoStream, [TestEvents.Event()])],
            [new StreamCheck("ledger-1", StreamState.NoStream)],
            TestContext.Current.CancellationToken);

        // Assert: what the default tenant holds under those names is not acme's; the append and the
        // check both fail there, and both are reported.
        refused.Conflicts.ShouldBe([new StreamConflict(0, "orders-1", StreamState.StreamRevision(0), null), new StreamConflict(1, "ledger-1", StreamState.StreamExists, null)]);
        written.ShouldHaveSingleItem().Revision.ShouldBe(0);
    }

    [Fact]
    public async Task ScanAll_ByARegularExpression_ShouldReturnTheTenantsOwnEventsAtPositionsTheTenantsShare()
    {
        // Arrange: both tenants number from 1, so each holds an event at positions 1 and 2, of
        // the same type under different stream names.
        var stores = Stores;
        var acme = await CreateTenantAsync("acme");
        var defaults = stores.GetStreams(TenantScope.Default);
        var acmes = stores.GetStreams(acme);
        var theirs = await defaults.AppendAsync("ledger-1", StreamState.NoStream, [TestEvents.Event("order_placed"), TestEvents.Event("order_placed")], TestContext.Current.CancellationToken);
        var ours = await acmes.AppendAsync("orders-1", StreamState.NoStream, [TestEvents.Event("order_placed"), TestEvents.Event("order_placed")], TestContext.Current.CancellationToken);
        await ReachAsync(stores.GetTail(TenantScope.Default), theirs.Sequence);
        var head = await ReachAsync(stores.GetTail(acme), ours.Sequence);

        // Act
        var forwards = await acmes.ScanAllAsync(EventTypeFilter.RegularExpression("^order_"), Direction.Forwards, 1, head, 1000, 10, TestContext.Current.CancellationToken);
        var backwards = await acmes.ScanAllAsync(EventTypeFilter.RegularExpression("^order_"), Direction.Backwards, head, head, 1000, 10, TestContext.Current.CancellationToken);

        // Assert: the events fetched are the tenant's, not whatever holds the positions.
        theirs.Sequence.ShouldBe(ours.Sequence);
        forwards.Events.Select(record => (record.Stream, record.Sequence)).ShouldBe([("orders-1", 1L), ("orders-1", 2L)]);
        backwards.Events.Select(record => (record.Stream, record.Sequence)).ShouldBe([("orders-1", 2L), ("orders-1", 1L)]);
    }

    private ITenantStores Stores => _host!.Services.GetRequiredService<ITenantStores>();

    private static EventData Correlated(string correlationId) =>
        new(Guid.NewGuid(), "order_placed", Encoding.UTF8.GetBytes("{\"orderId\":1}"), new JsonObject { [MetadataKeys.CorrelationId] = correlationId });

    private async Task<TenantScope> CreateTenantAsync(string name)
    {
        var tenant = await _host!.CreateTenantAsync(name);
        return TenantScope.OfStoreTenant(tenant.StoreTenantId);
    }

    /// <summary>The head once it has reached a position every event up to which is committed, within a time or not at all.</summary>
    private static async Task<long> ReachAsync(IStoreTail tail, long position, TimeSpan? within = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(within ?? TimeSpan.FromSeconds(10));
        var head = await tail.RefreshAsync(timeout.Token);
        while (head < position)
        {
            head = await tail.WaitForAdvanceAsync(head, timeout.Token);
        }

        return head;
    }

    /// <summary>Waits for the sequencer to pass a position of a tenant's sequence, which it does on the tails' cadence, and the tail to say so.</summary>
    private static async Task NumberedAsync(IStoreTail tail, long position)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await tail.WaitForNumberedAsync(position, timeout.Token);
    }
}
