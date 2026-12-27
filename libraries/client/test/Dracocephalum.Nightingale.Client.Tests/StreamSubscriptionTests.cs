using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Client.Tests;

public sealed class StreamSubscriptionTests
{
    private static readonly DateTimeOffset At = new(2026, 9, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Messages_ShouldYieldEverythingTheServerSaidInOrder()
    {
        // Arrange
        var (invoker, _) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 1, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } },
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
            new ReadResponse { Event = Recorded("orders-1", 1, 11) },
            new ReadResponse { CaughtUp = new CaughtUp { StreamLast = 1, At = Timestamp.FromDateTimeOffset(At) } },
            new ReadResponse { FellBehind = new FellBehind { StreamLast = 9, EventsBehind = 7, At = Timestamp.FromDateTimeOffset(At) } },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        var messages = new List<SubscriptionMessage>();
        await foreach (var message in subscription.Messages.WithCancellation(TestContext.Current.CancellationToken))
        {
            messages.Add(message);
        }

        // Assert
        (await subscription.Confirmed).ShouldBe(new SubscriptionMessage.Confirmed("s-1", StreamPosition.Revision.From(1)));
        messages.Count.ShouldBe(5);
        messages[0].ShouldBeOfType<SubscriptionMessage.Confirmed>().SubscriptionId.ShouldBe("s-1");
        messages[1].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Revision.ShouldBe(0);
        messages[2].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Revision.ShouldBe(1);
        messages[3].ShouldBe(new SubscriptionMessage.CaughtUp(StreamPosition.Revision.From(1), At));
        messages[4].ShouldBe(new SubscriptionMessage.FellBehind(StreamPosition.Revision.From(9), 7, At));
    }

    [Fact]
    public async Task SubscribeAsync_ByOrdinal_ShouldSendTheNumberingAndKeepEachEventsOrdinal()
    {
        // Arrange
        var numbered = Recorded("orders-1", 0, 10);
        numbered.Ordinal = 4;
        var (invoker, request) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 4, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal } },
            new ReadResponse { Event = numbered },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("$ce-orders").SubscribeAsync(StreamPosition.Ordinal.Start, cancellationToken: TestContext.Current.CancellationToken);
        var records = new List<EventRecord>();
        await foreach (var record in subscription.WithCancellation(TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        // Assert
        request()!.StreamPositionKind.ShouldBe(Protocols.Grpc.V1.StreamPositionKind.Ordinal);
        records.ShouldHaveSingleItem().Ordinal.ShouldBe(4);
    }

    [Fact]
    public async Task Enumerating_ShouldYieldOnlyTheEvents()
    {
        // Arrange
        var (invoker, _) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 0, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } },
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
            new ReadResponse { CaughtUp = new CaughtUp { StreamLast = 0, At = Timestamp.FromDateTimeOffset(At) } },
            new ReadResponse { Event = Recorded("orders-1", 1, 11) },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        var revisions = new List<long>();
        await foreach (var record in subscription.WithCancellation(TestContext.Current.CancellationToken))
        {
            revisions.Add(record.Revision);
        }

        // Assert
        revisions.ShouldBe([0, 1]);
    }

    [Fact]
    public async Task SubscribeAsync_ToAll_ShouldAskForAllFromTheEndAsASubscription()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-2", StreamLast = 40, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence } }]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream(StreamNames.All).SubscribeAsync(StreamPosition.End, cancellationToken: TestContext.Current.CancellationToken);
        var confirmed = await subscription.Confirmed;

        // Assert
        confirmed.StreamLast.ShouldBe(StreamPosition.Sequence.From(40));
        var sent = request().ShouldNotBeNull();
        sent.Stream.ShouldBe("$all");
        sent.ModeCase.ShouldBe(ReadRequest.ModeOneofCase.Subscription);
        sent.FromCase.ShouldBe(ReadRequest.FromOneofCase.End);
    }

    [Fact]
    public async Task SubscribeAsync_ToAllWithAFilter_ShouldSendItWithTheIntervalAndYieldTheCheckpoints()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-3", StreamLast = 40, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence } },
            new ReadResponse { Checkpoint = new Checkpoint { Position = 1024, At = Timestamp.FromDateTimeOffset(At) } },
            new ReadResponse { Event = Recorded("orders-1", 0, 1030) },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream(StreamNames.All).SubscribeAsync(StreamPosition.Start, EventTypeFilter.Prefix("Order"), checkpointInterval: 7, cancellationToken: TestContext.Current.CancellationToken);
        var messages = new List<SubscriptionMessage>();
        await foreach (var message in subscription.Messages.WithCancellation(TestContext.Current.CancellationToken))
        {
            messages.Add(message);
        }

        // Assert
        messages[1].ShouldBe(new SubscriptionMessage.Checkpoint(StreamPosition.Sequence.From(1024), At));
        messages[2].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Sequence.ShouldBe(1030);
        var sent = request().ShouldNotBeNull();
        sent.Filter.EventType.Prefix.ShouldBe(["Order"]);
        sent.Filter.CheckpointInterval.ShouldBe(7u);
    }

    [Fact]
    public async Task ReadAsync_OfAllWithAFilter_ShouldSendIt()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([new ReadResponse { Range = new Protocols.Grpc.V1.StreamRange { First = 0, Last = 0, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence } }]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var read = sut.GetStream(StreamNames.All).ReadAsync(Direction.Backwards, StreamPosition.End, 5, StreamFilter.RegularExpression("^orders-"), TestContext.Current.CancellationToken);
        await read.StreamRange;

        // Assert
        var sent = request().ShouldNotBeNull();
        sent.Filter.StreamName.Regex.ShouldBe("^orders-");
        sent.Direction.ShouldBe(ReadDirection.Backwards);
    }

    [Fact]
    public async Task SubscribeAsync_WhenFromAPosition_ShouldSendItInclusive()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.From(7), cancellationToken: TestContext.Current.CancellationToken);
        var delivered = 0;
        await foreach (var record in subscription.WithCancellation(TestContext.Current.CancellationToken))
        {
            delivered++;
        }

        // Assert
        delivered.ShouldBe(0);
        request().ShouldNotBeNull().Position.ShouldBe(7);
    }

    [Fact]
    public async Task Confirmed_WhenTheServerFailsTheCallWithoutAReason_ShouldFaultWithTheCallException()
    {
        // Arrange: a status with no error detail maps to nothing, so the call exception is what the
        // consumer gets, with its status code.
        var (invoker, _) = FakeStreamsCall.Read([], new Status(StatusCode.InvalidArgument, "A subscription reads forwards."));
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var exception = await Should.ThrowAsync<RpcException>(() => subscription.Confirmed);
        exception.StatusCode.ShouldBe(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task Messages_WhenTheServerSendsSomethingASubscriptionDoesNotCarry_ShouldPassOverIt()
    {
        // Arrange: a message with no content this build knows, as a newer server might send.
        var (invoker, _) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 0, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } },
            new ReadResponse(),
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        var messages = await subscription.Messages.ToListAsync(TestContext.Current.CancellationToken);

        // Assert
        messages.Count.ShouldBe(2);
        messages[1].ShouldBeOfType<SubscriptionMessage.Recorded>().Record.Sequence.ShouldBe(10);
    }

    [Fact]
    public async Task DisposeAsync_WhenCalledAgain_ShouldDoNothing()
    {
        // Arrange
        var (invoker, _) = FakeStreamsCall.Read([new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 0, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } }]);
        await using var sut = new NightingaleClient(invoker);
        var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        await subscription.DisposeAsync();

        // Act & Assert
        await Should.NotThrowAsync(async () => await subscription.DisposeAsync());
    }

    [Fact]
    public async Task ReadAsync_OfAll_ShouldReadAllAndReportTheHead()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read(
        [
            new ReadResponse { Range = new Protocols.Grpc.V1.StreamRange { First = 0, Last = 11, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence } },
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
            new ReadResponse { Event = Recorded("orders-2", 0, 11) },
        ]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using var read = sut.GetStream(StreamNames.All).ReadAsync(Direction.Forwards, StreamPosition.Start, 2, cancellationToken: TestContext.Current.CancellationToken);
        var positions = new List<long>();
        await foreach (var record in read.WithCancellation(TestContext.Current.CancellationToken))
        {
            positions.Add(record.Sequence);
        }

        // Assert
        (await read.StreamRange).ShouldBe(StreamRange.From(StreamPositionKind.Sequence, 0, 11));
        positions.ShouldBe([10, 11]);
        request().ShouldNotBeNull().Stream.ShouldBe("$all");
    }

    [Fact]
    public async Task DisposeAsync_WhenNobodyReadsWhatTheServerSent_ShouldEndAndNotWaitForTheConsumer()
    {
        // Arrange: the confirmation fills the one slot, and the events behind it have nowhere to
        // go; the consumer looked at the confirmation and stopped reading.
        var (invoker, _) = FakeStreamsCall.Read(
        [
            new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 1, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } },
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
            new ReadResponse { Event = Recorded("orders-1", 1, 11) },
        ]);
        await using var sut = new NightingaleClient(invoker);
        var subscription = sut.GetStream("orders-1").SubscribeAsync(StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        await subscription.Confirmed;

        // Act & Assert: disposal stops the pump where it waits for the slot.
        await subscription.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task DisposeAsync_OfAReadNobodyFinished_ShouldEndAndNotWaitForTheConsumer()
    {
        // Arrange: the consumer read the head and stopped, with events still coming.
        var (invoker, _) = FakeStreamsCall.Read(
        [
            new ReadResponse { Range = new Protocols.Grpc.V1.StreamRange { First = 0, Last = 2, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } },
            new ReadResponse { Event = Recorded("orders-1", 0, 10) },
            new ReadResponse { Event = Recorded("orders-1", 1, 11) },
            new ReadResponse { Event = Recorded("orders-1", 2, 12) },
        ]);
        await using var sut = new NightingaleClient(invoker);
        var read = sut.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: TestContext.Current.CancellationToken);
        await read.StreamRange;

        // Act & Assert
        await read.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private static RecordedEvent Recorded(string stream, long revision, long position) => new()
    {
        Id = Guid.NewGuid().ToString("D"),
        Stream = stream,
        Revision = revision,
        Sequence = position,
        EventType = "order_placed",
        Created = Timestamp.FromDateTimeOffset(At),
        Data = ByteString.CopyFromUtf8("{}"),
        Metadata = ByteString.Empty,
    };

    [Fact]
    public async Task ReadAsync_ShouldSendTheKindAsStatedAndTakeTheReadsKindFromTheAnswer()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([new ReadResponse { Range = new Protocols.Grpc.V1.StreamRange { First = 0, Last = 0, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision } }]);
        await using var sut = new NightingaleClient(invoker);

        // Act
        await using (var read = sut.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.From(0), cancellationToken: TestContext.Current.CancellationToken))
        {
            (await read.StreamRange).ShouldBe(StreamRange.From(StreamPositionKind.Revision, 0, 0));
        }

        // Assert: the kind goes as the caller stated it, none here, and the answer says the read's.
        request()!.StreamPositionKind.ShouldBe(Protocols.Grpc.V1.StreamPositionKind.Any);
    }
}
