using System.Text;
using System.Text.Json.Nodes;
using Dracocephalum.Nightingale.Server.Auth;
using FakeItEasy;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>
/// The rules of the calls on a stream that are not reads, asked of the manager with no transport
/// in between: who may, what a stream's shape supports, what the host allows, and what an append
/// may carry.
/// </summary>
public sealed class StreamManagerTests
{
    private static readonly NightingalePrincipal User = new("writer", CredentialRole.User, null, "Basic");
    private static readonly NightingalePrincipal Ops = new("ops", CredentialRole.Ops, null, "Basic");

    private readonly IStreamStore _store = A.Fake<IStreamStore>(options => options.Strict());
    private readonly TestOptions _options = new();
    private readonly FakeTail _tail = new();

    [Fact]
    public async Task AppendAsync_ShouldStoreTheEventsUnderTheExpectedState()
    {
        // Arrange
        var expected = new AppendResult(1, 42);
        A.CallTo(() => _store.AppendAsync("orders-1", StreamState.NoStream, A<IReadOnlyList<EventData>>.That.Matches(events => events.Count == 2), A<CancellationToken>._)).Returns(expected);

        // Act
        var result = await As(User).AppendAsync("orders-1", StreamState.NoStream, Events(2), TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBe(expected);
    }

    [Fact]
    public async Task AppendAsync_WhenThereAreMoreEventsThanTheHostAllows_ShouldRefuseAtTheFirstTooManyAndReadNoFurther()
    {
        // Arrange
        _options.MaxEventsPerAppend = 2;
        var taken = 0;

        // Act
        var refused = await Should.ThrowAsync<AppendSizeExceededException>(async () => await As(User).AppendAsync("orders-1", StreamState.Any, Counted(), TestContext.Current.CancellationToken));

        // Assert: the third event was taken and refused, and the fourth never asked for.
        (refused.Stream, refused.Limit).ShouldBe(("orders-1", 2));
        taken.ShouldBe(3);
        A.CallTo(_store).MustNotHaveHappened();

        async IAsyncEnumerable<EventData> Counted()
        {
            for (var i = 0; i < 4; i++)
            {
                taken++;
                yield return Event();
                await Task.Yield();
            }
        }
    }

    [Fact]
    public async Task AppendAsync_WhenThereIsNoEvent_ShouldRefuse()
    {
        // Act
        var refused = await Should.ThrowAsync<ArgumentException>(async () => await As(User).AppendAsync("orders-1", StreamState.Any, Events(0), TestContext.Current.CancellationToken));

        // Assert
        refused.Message.ShouldBe("An append carries at least one event.");
    }

    [Theory]
    [InlineData("", "{}", null, "Every event needs a type.")]
    [InlineData("order_placed", "", null, "An event carries JSON data, binary data, or both.")]
    [InlineData("order_placed", "{}", "image/png", "$binary-content-type describes binary data, and the event carries none.")]
    public async Task AppendAsync_WhenAnEventIsNotWellFormed_ShouldRefuseSayingWhy(string type, string data, string? binaryContentType, string expected)
    {
        // Arrange
        var metadata = binaryContentType is null ? null : new JsonObject { [MetadataKeys.BinaryContentType] = binaryContentType };
        var malformed = new EventData(Guid.NewGuid(), type, Encoding.UTF8.GetBytes(data), metadata);

        // Act
        var refused = await Should.ThrowAsync<ArgumentException>(async () => await As(User).AppendAsync("orders-1", StreamState.Any, Of(malformed), TestContext.Current.CancellationToken));

        // Assert
        refused.Message.ShouldBe(expected.Replace("$binary-content-type", MetadataKeys.BinaryContentType, StringComparison.Ordinal));
        A.CallTo(_store).MustNotHaveHappened();
    }

    [Fact]
    public async Task AppendAsync_WhenTheStreamIsNotOneToAppendTo_ShouldRefuseBeforeAnEventIsTaken()
    {
        // Arrange
        var taken = 0;

        // Act
        var refused = await Should.ThrowAsync<StreamOperationNotSupportedException>(async () => await As(User).AppendAsync("$all", StreamState.Any, Counted(), TestContext.Current.CancellationToken));

        // Assert
        refused.Operation.ShouldBe(StreamOperation.Append);
        taken.ShouldBe(0);

        async IAsyncEnumerable<EventData> Counted()
        {
            taken++;
            await Task.Yield();
            yield return Event();
        }
    }

    [Fact]
    public async Task AppendToStreamsAsync_ShouldGatherEachStreamsEventsUnderItsHeader()
    {
        // Arrange
        IReadOnlyList<StreamAppend>? stored = null;
        A.CallTo(() => _store.AppendToStreamsAsync(A<IReadOnlyList<StreamAppend>>._, A<IReadOnlyList<StreamCheck>>._, A<CancellationToken>._))
            .Invokes(call => stored = call.GetArgument<IReadOnlyList<StreamAppend>>(0))
            .Returns([]);
        StreamAppendPart[] parts =
        [
            new StreamAppendPart.OfStream("orders-1", StreamState.Any),
            new StreamAppendPart.OfEvent(Event()),
            new StreamAppendPart.OfEvent(Event()),
            new StreamAppendPart.OfStream("orders-2", StreamState.NoStream),
            new StreamAppendPart.OfEvent(Event()),
            new StreamAppendPart.OfCheck("orders-3", StreamState.StreamExists),
        ];

        // Act
        await As(User).AppendToStreamsAsync(Of(parts), TestContext.Current.CancellationToken);

        // Assert
        var appends = stored.ShouldNotBeNull().Cast<StreamAppend.OfEvents>().Select(append => (append.Stream, append.Events.Count)).ToList();
        appends.ShouldBe([("orders-1", 2), ("orders-2", 1)]);
        A.CallTo(() => _store.AppendToStreamsAsync(A<IReadOnlyList<StreamAppend>>._, A<IReadOnlyList<StreamCheck>>.That.Matches(checks => checks.Count == 1 && checks[0].Stream == "orders-3"), A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AppendToStreamsAsync_WhenAnEventComesBeforeAnyHeader_ShouldRefuse()
    {
        // Act
        var refused = await Should.ThrowAsync<ArgumentException>(async () => await As(User).AppendToStreamsAsync(Of<StreamAppendPart>(new StreamAppendPart.OfEvent(Event())), TestContext.Current.CancellationToken));

        // Assert
        refused.Message.ShouldBe("An event of an append to several streams follows the header of its stream.");
    }

    [Fact]
    public async Task AppendToStreamsAsync_WhenThereAreMoreEventsThanTheHostAllows_ShouldCountAcrossTheStreams()
    {
        // Arrange
        _options.MaxEventsPerAppend = 2;
        StreamAppendPart[] parts =
        [
            new StreamAppendPart.OfStream("orders-1", StreamState.Any),
            new StreamAppendPart.OfEvent(Event()),
            new StreamAppendPart.OfStream("orders-2", StreamState.Any),
            new StreamAppendPart.OfEvent(Event()),
            new StreamAppendPart.OfEvent(Event()),
        ];

        // Act
        var refused = await Should.ThrowAsync<AppendSizeExceededException>(async () => await As(User).AppendToStreamsAsync(Of(parts), TestContext.Current.CancellationToken));

        // Assert
        (refused.Stream, refused.Limit).ShouldBe(("orders-2", 2));
    }

    [Theory]
    [InlineData(DeletionLevel.None, false, false)]
    [InlineData(DeletionLevel.Archive, true, false)]
    [InlineData(DeletionLevel.Delete, true, true)]
    public async Task ArchiveAndDelete_ShouldBeAllowedOnlyWhereTheHostsLevelReachesThem(DeletionLevel allowed, bool archives, bool deletes)
    {
        // Arrange
        _options.Deletion.Allowed = allowed;
        A.CallTo(() => _store.ArchiveAsync("orders-1", StreamState.Any, A<CancellationToken>._)).Returns(Task.CompletedTask);
        A.CallTo(() => _store.DeleteAsync("orders-1", StreamState.Any, A<CancellationToken>._)).Returns(Task.CompletedTask);
        var sut = As(Ops);

        // Act
        var archive = await Record.ExceptionAsync(() => sut.ArchiveAsync("orders-1", StreamState.Any, TestContext.Current.CancellationToken));
        var delete = await Record.ExceptionAsync(() => sut.DeleteAsync("orders-1", StreamState.Any, TestContext.Current.CancellationToken));

        // Assert
        (archive is null).ShouldBe(archives);
        (delete is null).ShouldBe(deletes);
        if (!deletes)
        {
            var refused = delete.ShouldBeOfType<DeletionDisabledException>();
            (refused.Stream, refused.Operation, refused.Allowed).ShouldBe(("orders-1", "Delete", allowed.ToString()));
        }
    }

    [Fact]
    public async Task ArchiveAsync_ShouldNeedTheOpsRole()
    {
        // Arrange
        _options.Deletion.Allowed = DeletionLevel.Delete;

        // Act
        var denied = await Should.ThrowAsync<AccessDeniedException>(async () => await As(User).ArchiveAsync("orders-1", StreamState.Any, TestContext.Current.CancellationToken));

        // Assert
        denied.Required.ShouldBe(CredentialRole.Ops);
        A.CallTo(_store).MustNotHaveHappened();
    }

    [Fact]
    public async Task SetMetadataAsync_WhenASettingIsNotOneItMayHave_ShouldRefuseBeforeTheStoreIsAsked()
    {
        // Act
        var act = async () => await As(User).SetMetadataAsync("orders-1", StreamState.Any, new StreamMetadata { MaxCount = 0 }, TestContext.Current.CancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
        A.CallTo(_store).MustNotHaveHappened();
    }

    [Fact]
    public async Task GetCapabilitiesAsync_ShouldSayWhatTheCallerMayDoHere()
    {
        // Arrange
        _options.Deletion.Allowed = DeletionLevel.Archive;

        // Act
        var asUser = await As(User).GetCapabilitiesAsync("orders-1", TestContext.Current.CancellationToken);
        var asOps = await As(Ops).GetCapabilitiesAsync("orders-1", TestContext.Current.CancellationToken);
        var ofAll = await As(Ops).GetCapabilitiesAsync("$all", TestContext.Current.CancellationToken);

        // Assert
        (asUser.CanAppend, asUser.CanArchive, asUser.CanDelete).ShouldBe((true, false, false));
        (asOps.CanAppend, asOps.CanArchive, asOps.CanDelete).ShouldBe((true, true, false));
        (ofAll.DefaultPositionKind, ofAll.CanAppend, ofAll.CanArchive).ShouldBe((StreamPositionKind.Sequence, false, false));
    }

    [Fact]
    public async Task ReadAsync_WhenAPlainStreamIsNotThere_ShouldSaySoBeforeAnythingIsHandedOver()
    {
        // Arrange
        A.CallTo(() => _store.ReadEventualAsync("orders-1", Direction.Forwards, null, 10, A<CancellationToken>._)).Returns((StreamSlice?)null);

        // Act
        var missing = await Should.ThrowAsync<StreamNotFoundException>(async () => await As(User).ReadAsync("orders-1", Direction.Forwards, StreamPosition.Start, 10, null, TestContext.Current.CancellationToken));

        // Assert
        missing.Stream.ShouldBe("orders-1");
    }

    [Fact]
    public async Task ReadAsync_WhenAPlainStreamHasMoreThanAPage_ShouldGiveItsRangeThenReadOnAsTheEventsAreTaken()
    {
        // Arrange: a page is as many as the manager asks of the store at once.
        var range = StreamRange.From(StreamPositionKind.Revision, 0, StreamManager.PageSize);
        var firstPage = Enumerable.Range(0, StreamManager.PageSize).Select(revision => Recorded(revision, revision + 1)).ToList();
        A.CallTo(() => _store.ReadEventualAsync("orders-1", Direction.Forwards, null, StreamManager.PageSize, A<CancellationToken>._)).Returns(new StreamSlice(range, firstPage));
        A.CallTo(() => _store.ReadEventualAsync("orders-1", Direction.Forwards, StreamManager.PageSize, 1, A<CancellationToken>._)).Returns(new StreamSlice(range, [Recorded(StreamManager.PageSize, 1000)]));

        // Act
        var read = await As(User).ReadAsync("orders-1", Direction.Forwards, StreamPosition.Start, StreamManager.PageSize + 1, null, TestContext.Current.CancellationToken);
        A.CallTo(() => _store.ReadEventualAsync("orders-1", A<Direction>._, A<long?>._, A<int>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        var revisions = await read.Events.Select(record => record.Revision).ToListAsync(TestContext.Current.CancellationToken);

        // Assert
        (read.PositionKind, read.Range).ShouldBe((StreamPositionKind.Revision, range));
        revisions.Count.ShouldBe(StreamManager.PageSize + 1);
        revisions[^1].ShouldBe(StreamManager.PageSize);
    }

    [Fact]
    public async Task ReadAsync_WhenAllIsReadForwardsFromTheStart_ShouldBeASnapshotUpToTheHeadAsItStood()
    {
        // Arrange
        _tail.Advance(20);
        A.CallTo(() => _store.ReadAllAsync(Direction.Forwards, 0, 20, 10, A<CancellationToken>._)).Returns([Recorded(0, 5), Recorded(1, 20)]);

        // Act
        var read = await As(User).ReadAsync("$all", Direction.Forwards, StreamPosition.Start, 10, null, TestContext.Current.CancellationToken);
        _tail.Advance(25);
        var sequences = await read.Events.Select(record => record.Sequence).ToListAsync(TestContext.Current.CancellationToken);

        // Assert
        (read.PositionKind, read.Range).ShouldBe((StreamPositionKind.Sequence, StreamRange.From(StreamPositionKind.Sequence, 0, 20)));
        sequences.ShouldBe([5, 20]);
    }

    [Theory]
    [InlineData(true, 17)]
    [InlineData(false, 0)]
    public async Task ReadAsync_WhenAVirtualStreamIsReadBackwards_ShouldBeginAtItsLastFromTheEndAndReadNothingFromItsStart(bool fromEnd, int expectedReads)
    {
        // Arrange: the category's events lie from 3 to 17, and the store's head is at 20.
        var orders = new VirtualStreamName(VirtualStreamKind.Category, "orders");
        _tail.Advance(20);
        A.CallTo(() => _store.GetVirtualStreamRangeAsync(orders, 20, A<CancellationToken>._)).Returns(StreamRange.From(StreamPositionKind.Sequence, 3, 17));
        A.CallTo(() => _store.ReadVirtualAsync(orders, Direction.Backwards, 17, 20, 10, A<CancellationToken>._)).Returns([Recorded(0, 17)]);

        // Act
        var read = await As(User).ReadAsync("$ce-orders", Direction.Backwards, fromEnd ? StreamPosition.End : StreamPosition.Start, 10, null, TestContext.Current.CancellationToken);
        var sequences = await read.Events.Select(record => record.Sequence).ToListAsync(TestContext.Current.CancellationToken);

        // Assert: backwards from the start is from position 0, below the stream's first, as a plain stream's is from revision 0.
        sequences.ShouldBe(expectedReads == 0 ? [] : [17L]);
        read.Range.ShouldBe(StreamRange.From(StreamPositionKind.Sequence, 3, 17));
    }

    [Fact]
    public async Task ReadAsync_WhenAVirtualStreamHasNothingInIt_ShouldGiveNoRangeAndNoEvents()
    {
        // Arrange
        var orders = new VirtualStreamName(VirtualStreamKind.Category, "orders");
        A.CallTo(() => _store.GetVirtualStreamRangeAsync(orders, 0, A<CancellationToken>._)).Returns((StreamRange?)null);

        // Act
        var read = await As(User).ReadAsync("$ce-orders", Direction.Forwards, StreamPosition.Start, 10, null, TestContext.Current.CancellationToken);

        // Assert
        read.Range.ShouldBeNull();
        (await read.Events.ToListAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadAsync_WhenByOrdinalOnAStoreWithoutOrdinals_ShouldRefuse()
    {
        // Arrange
        A.CallTo(() => _store.OrdinalsEnabled).Returns(false);

        // Act
        var refused = await Should.ThrowAsync<OrdinalsNotEnabledException>(async () => await As(User).ReadAsync("$ce-orders", Direction.Forwards, StreamPosition.Ordinal.Start, 10, null, TestContext.Current.CancellationToken));

        // Assert
        refused.Stream.ShouldBe("$ce-orders");
    }

    [Fact]
    public async Task ReadAsync_WhenAFilterIsGivenForAStreamThatIsNotAll_ShouldRefuse()
    {
        // Act
        var refused = await Should.ThrowAsync<StreamOperationNotSupportedException>(async () => await As(User).ReadAsync("orders-1", Direction.Forwards, StreamPosition.Start, 10, EventTypeFilter.Prefix("order_"), TestContext.Current.CancellationToken));

        // Assert
        refused.Operation.ShouldBe(StreamOperation.Filter);
    }

    [Fact]
    public async Task ReadAsync_WhenTheCountIsNotPositive_ShouldRefuse()
    {
        // Act
        var refused = await Should.ThrowAsync<ArgumentException>(async () => await As(User).ReadAsync("orders-1", Direction.Forwards, StreamPosition.Start, 0, null, TestContext.Current.CancellationToken));

        // Assert
        refused.Message.ShouldBe("A read needs a positive count.");
    }

    [Fact]
    public async Task SubscribeAsync_ShouldGiveASubscriptionInTheStreamsOwnKindAndReadNothingYet()
    {
        // Act
        var subscription = await As(User).SubscribeAsync("orders-1", StreamPosition.Start, null, 0, TestContext.Current.CancellationToken);

        // Assert
        subscription.PositionKind.ShouldBe(StreamPositionKind.Revision);
        A.CallTo(_store).MustNotHaveHappened();
    }

    [Fact]
    public async Task SubscribeAsync_WhenAFilterIsGivenForAStreamThatIsNotAll_ShouldRefuse()
    {
        // Act
        var refused = await Should.ThrowAsync<StreamOperationNotSupportedException>(async () => await As(User).SubscribeAsync("orders-1", StreamPosition.Start, EventTypeFilter.Prefix("order_"), 0, TestContext.Current.CancellationToken));

        // Assert
        refused.Operation.ShouldBe(StreamOperation.Filter);
    }

    private static EventRecord Recorded(long revision, long sequence) =>
        new(Guid.NewGuid(), "orders-1", revision, sequence, "order_placed", DateTimeOffset.UnixEpoch, Encoding.UTF8.GetBytes("{}"), new JsonObject());

    private static EventData Event() => new(Guid.NewGuid(), "order_placed", Encoding.UTF8.GetBytes("{}"));

    private static IAsyncEnumerable<EventData> Events(int count) => Of(Enumerable.Range(0, count).Select(_ => Event()).ToArray());

    private static async IAsyncEnumerable<T> Of<T>(params T[] items)
    {
        foreach (var item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    /// <summary>The manager as one call has it: made for the call, whose caller it is asked about.</summary>
    private StreamManager As(NightingalePrincipal caller)
    {
        var call = new CallContext(new Authorizer());
        call.Open(caller, TenantSelection.None);
        var stores = new TenantStores(_store, A.Fake<IPersistentSubscriptionRepository>(options => options.Strict()), _tail);
        return new StreamManager(_options, call, stores, new StreamRouters(stores), TimeProvider.System);
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }
}
