using System.Text;
using System.Text.Json.Nodes;
using Dracocephalum.Nightingale.Server.Subscriptions;
using FakeItEasy;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Subscriptions;

/// <summary>
/// The subscription a client is served, read with no wire in between: what it says and in which
/// order, for a plain stream that has events, that is followed from its end, and that is not
/// there yet; and for <c>$all</c>, <c>$all</c> under a filter and a virtual stream, by sequence and by ordinal.
/// </summary>
public sealed class StreamSubscriptionTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 21, 8, 0, 0, TimeSpan.Zero);

    private readonly IStreamStore _store = A.Fake<IStreamStore>(options => options.Strict());
    private readonly FakeTail _tail = new();
    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task ReadAsync_WhenAPlainStreamHasEvents_ShouldConfirmWithItsLastDeliverThemAndSayItHasCaughtUp()
    {
        // Arrange
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, 0, StreamManager.PageSize, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 1), [Recorded(0, 10), Recorded(1, 11)]));
        var sut = Subscribe(router, "orders-1", StreamPosition.Start);

        // Act
        var messages = await TakeAsync(sut, 4);

        // Assert
        sut.PositionKind.ShouldBe(StreamPositionKind.Revision);
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBe(StreamPosition.Revision.From(1));
        messages.OfType<SubscriptionMessage.Recorded>().Select(message => message.Record.Revision).ShouldBe([0, 1]);
        messages[3].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Revision.From(1), Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAPlainStreamIsFollowedFromItsEnd_ShouldDeliverOnlyWhatComesAfter()
    {
        // Arrange: the stream goes to revision 5; the router then brings revision 6.
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, long.MaxValue, StreamManager.PageSize, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 5), []));
        A.CallTo(() => _store.ReadPointersAsync(1, 20, StreamRouter.PointerPage, A<CancellationToken>._))
            .Returns([new EventPointer("orders-1", 6, 20, "order_placed")]);
        A.CallTo(() => _store.ReadAsStoredAsync("orders-1", 6, 1, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 6), [Recorded(6, 20)]));
        var sut = Subscribe(router, "orders-1", StreamPosition.End);
        using var abandon = Abandon();
        var feed = sut.ReadAsync(abandon.Token).GetAsyncEnumerator(abandon.Token);

        // Act
        var messages = new List<SubscriptionMessage>();
        for (var i = 0; i < 2; i++)
        {
            (await feed.MoveNextAsync()).ShouldBeTrue();
            messages.Add(feed.Current);
        }

        _tail.Advance(20);
        for (var i = 0; i < 2; i++)
        {
            (await feed.MoveNextAsync()).ShouldBeTrue();
            messages.Add(feed.Current);
        }

        await feed.DisposeAsync();

        // Assert
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBe(StreamPosition.Revision.From(5));
        messages[1].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Revision.From(5), Now));
        messages[2].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Revision.ShouldBe(6);
        messages[3].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Revision.From(6), Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAPlainStreamIsNotThereYet_ShouldConfirmWithNoLastAndWaitForIt()
    {
        // Arrange
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, 0, StreamManager.PageSize, A<CancellationToken>._)).Returns((StreamSlice?)null);
        var sut = Subscribe(router, "orders-1", StreamPosition.Start);

        // Act
        var messages = await TakeAsync(sut, 2);

        // Assert
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBeNull();
        messages[1].ShouldBe(new SubscriptionMessage.CaughtUp(null, Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAllIsFollowedFromTheStart_ShouldConfirmWithTheHeadCatchUpToItAndSayItHasCaughtUp()
    {
        // Arrange
        _tail.Advance(20);
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.ReadAllAsync(Direction.Forwards, 0, 20, StreamManager.PageSize, A<CancellationToken>._)).Returns([Recorded(0, 5), Recorded(1, 20)]);
        var sut = Subscribe(router, "$all", StreamPosition.Start);

        // Act
        var messages = await TakeAsync(sut, 4);

        // Assert
        sut.PositionKind.ShouldBe(StreamPositionKind.Sequence);
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBe(StreamPosition.Sequence.From(20));
        messages.OfType<SubscriptionMessage.Recorded>().Select(message => message.Record.Sequence).ShouldBe([5, 20]);
        messages[3].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Sequence.From(20), Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAllIsFollowedUnderAFilter_ShouldCheckpointAStretchThatHeldNothingForIt()
    {
        // Arrange: twenty positions, none kept, and a checkpoint asked for every ten examined.
        _tail.Advance(20);
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        var kept = EventTypeFilter.Prefix("invoice_");
        A.CallTo(() => _store.ScanAllAsync(kept, Direction.Forwards, 0, 20, StreamManager.ScanWindow, StreamManager.PageSize, A<CancellationToken>._)).Returns(new ScannedSlice([], 20));
        var sut = Subscribe(router, "$all", StreamPosition.Start, kept, checkpointInterval: 10);

        // Act
        var messages = await TakeAsync(sut, 3);

        // Assert
        messages[1].ShouldBe(new SubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(20), Now));
        messages[2].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Sequence.From(20), Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAVirtualStreamIsFollowed_ShouldConfirmAndCatchUpWithItsOwnLastAndNotTheStores()
    {
        // Arrange: the store's head is at 20, and the category's last event at 17.
        var orders = new VirtualStreamName(VirtualStreamKind.Category, "orders");
        _tail.Advance(20);
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.GetVirtualStreamRangeAsync(orders, 20, A<CancellationToken>._)).Returns(StreamRange.From(StreamPositionKind.Sequence, 3, 17));
        A.CallTo(() => _store.ReadVirtualAsync(orders, Direction.Forwards, 0, 20, StreamManager.PageSize, A<CancellationToken>._)).Returns([Recorded(0, 3), Recorded(1, 17)]);
        var sut = Subscribe(router, "$ce-orders", StreamPosition.Start);

        // Act
        var messages = await TakeAsync(sut, 4);

        // Assert
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBe(StreamPosition.Sequence.From(17));
        messages[3].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Sequence.From(17), Now));
    }

    [Fact]
    public async Task ReadAsync_WhenAVirtualStreamIsFollowedByOrdinalFromItsEnd_ShouldConfirmWithTheHighestOrdinalAndDeliverTheNextOneNumbered()
    {
        // Arrange: ordinals go to 7, with everything up to the head numbered; the next read finds ordinal 8.
        var orders = new VirtualStreamName(VirtualStreamKind.Category, "orders");
        _tail.Advance(20);
        _tail.Number(20);
        await using var router = new StreamRouter(_store, _tail, StringComparer.Ordinal);
        A.CallTo(() => _store.GetOrdinalRangeAsync(orders, A<CancellationToken>._)).Returns(StreamRange.From(StreamPositionKind.Ordinal, 0, 7));
        A.CallTo(() => _store.ReadByOrdinalAsync(orders, Direction.Forwards, 8, StreamManager.PageSize, A<CancellationToken>._))
            .Returns([Recorded(0, 20) with { Ordinal = 8 }]);
        var sut = Subscribe(router, "$ce-orders", StreamPosition.Ordinal.End);

        // Act
        var messages = await TakeAsync(sut, 3);

        // Assert
        sut.PositionKind.ShouldBe(StreamPositionKind.Ordinal);
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().StreamLast.ShouldBe(StreamPosition.Ordinal.From(7));
        messages[1].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Ordinal.ShouldBe(8);
        messages[2].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Ordinal.From(8), Now));
    }

    private StreamSubscription Subscribe(StreamRouter router, string stream, StreamPosition from, EventFilter? filter = null, int checkpointInterval = StreamManager.DefaultCheckpointInterval) =>
        new(_store, _tail, router, StreamDescriptor.Parse(stream), from, filter, checkpointInterval, _time);

    private static async Task<List<SubscriptionMessage>> TakeAsync(StreamSubscription subscription, int count)
    {
        using var abandon = Abandon();
        return await subscription.ReadAsync(abandon.Token).Take(count).ToListAsync(abandon.Token);
    }

    /// <summary>
    /// A subscription has no end, so one that leaves out a message a test waits for waits for
    /// good: the read is abandoned after a while, and the test fails on that instead of hanging.
    /// </summary>
    private static CancellationTokenSource Abandon()
    {
        var abandon = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        abandon.CancelAfter(TimeSpan.FromSeconds(10));
        return abandon;
    }

    private static EventRecord Recorded(long revision, long sequence) =>
        new(Guid.NewGuid(), "orders-1", revision, sequence, "order_placed", Now, Encoding.UTF8.GetBytes("{}"), new JsonObject());
}
