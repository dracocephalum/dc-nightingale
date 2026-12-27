using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using FakeItEasy;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Client.Tests;

public sealed class StreamClientTests
{
    [Theory]
    [InlineData("orders-1")]
    [InlineData("$all")]
    [InlineData("$ce-orders")]
    public async Task GetStream_ShouldKeepTheNameAndAskTheServerNothing(string name)
    {
        // Arrange: a strict invoker proves no call is made.
        var invoker = A.Fake<CallInvoker>(options => options.Strict());
        await using var client = new NightingaleClient(invoker);

        // Act
        var sut = client.GetStream(name);

        // Assert
        sut.Name.ShouldBe(name);
    }

    [Fact]
    public async Task GetStream_WhenTheNameIsEmpty_ShouldThrow()
    {
        // Arrange
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));

        // Act & Assert
        Should.Throw<ArgumentException>(() => client.GetStream(string.Empty));
    }

    [Fact]
    public async Task ReadAsync_WhenCountIsZero_ShouldThrowBeforeCalling()
    {
        // Arrange
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));
        var sut = client.GetStream("orders-1");

        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => sut.ReadAsync(Direction.Forwards, StreamPosition.Start, 0, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadAsync_WithAFilterOnAStreamThatTakesNone_ShouldSendItAndLeaveTheRefusalToTheServer()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([]);
        await using var client = new NightingaleClient(invoker);
        var sut = client.GetStream("orders-1");

        // Act
        await using var read = sut.ReadAsync(Direction.Backwards, StreamPosition.End, 10, EventTypeFilter.Prefix("Order"), TestContext.Current.CancellationToken);

        // Assert
        var sent = request().ShouldNotBeNull();
        sent.Stream.ShouldBe("orders-1");
        sent.Direction.ShouldBe(ReadDirection.Backwards);
        sent.Count.ShouldBe(10UL);
        sent.FromCase.ShouldBe(ReadRequest.FromOneofCase.End);
        sent.Filter.ShouldNotBeNull();
    }

    [Fact]
    public async Task SubscribeAsync_ShouldAskForTheStreamFromThePositionAsASubscription()
    {
        // Arrange
        var (invoker, request) = FakeStreamsCall.Read([new ReadResponse { Confirmed = new SubscriptionConfirmed { SubscriptionId = "s-1", StreamLast = 40, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence } }]);
        await using var client = new NightingaleClient(invoker);
        var sut = client.GetStream("$ce-orders");

        // Act
        await using var subscription = sut.SubscribeAsync(7, cancellationToken: TestContext.Current.CancellationToken);
        var confirmed = await subscription.Confirmed;

        // Assert
        confirmed.StreamLast.ShouldBe(StreamPosition.Sequence.From(40));
        var sent = request().ShouldNotBeNull();
        sent.Stream.ShouldBe("$ce-orders");
        sent.ModeCase.ShouldBe(ReadRequest.ModeOneofCase.Subscription);
        sent.Position.ShouldBe(7);
        sent.Filter.ShouldBeNull();
    }

    [Fact]
    public async Task ArchiveAsync_OnAStreamThatTakesNoArchive_ShouldThrowNotSupportedWithTheServersReason()
    {
        // Arrange: the client asks, and the server is the one that knows the stream cannot be archived.
        var refusal = FakeUnaryCall.Failure(StatusCode.InvalidArgument, "STREAM_OPERATION_NOT_SUPPORTED", ("stream", "$all"), ("operation", "archive"));
        await using var client = new NightingaleClient(FakeUnaryCall.Failing<ArchiveRequest, ArchiveResponse>(refusal));
        var sut = client.GetStream("$all");

        // Act
        var exception = await Should.ThrowAsync<NotSupportedException>(() => sut.ArchiveAsync(StreamState.Any, TestContext.Current.CancellationToken));

        // Assert
        exception.Message.ShouldBe("The server said why.");
    }

    [Fact]
    public async Task GetMetadataAsync_ShouldNameTheStreamInItsResult()
    {
        // Arrange
        var asked = new List<GetStreamMetadataRequest>();
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, new GetStreamMetadataResponse { Revision = 3, Metadata = new Protocols.Grpc.V1.StreamMetadata { MaxCount = 7 } }));
        var sut = client.GetStream("orders-1");

        // Act
        var result = await sut.GetMetadataAsync(TestContext.Current.CancellationToken);

        // Assert
        asked.ShouldHaveSingleItem().Stream.ShouldBe("orders-1");
        result.Stream.ShouldBe("orders-1");
        result.ExpectedState.ShouldBe(StreamState.StreamRevision(3));
        result.Metadata.MaxCount.ShouldBe(7);
    }

    [Fact]
    public async Task GetCapabilitiesAsync_ShouldAskForTheStreamAndGiveWhatTheServerSays()
    {
        // Arrange
        var asked = new List<GetStreamCapabilitiesRequest>();
        var answer = new GetStreamCapabilitiesResponse
        {
            DefaultPositionKind = Protocols.Grpc.V1.StreamPositionKind.Sequence,
            SupportedPositionKinds = { Protocols.Grpc.V1.StreamPositionKind.Sequence, Protocols.Grpc.V1.StreamPositionKind.Ordinal },
            CanArchive = true,
        };
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, answer));
        var sut = client.GetStream("$ce-orders");

        // Act
        var capabilities = await sut.GetCapabilitiesAsync(TestContext.Current.CancellationToken);
        await sut.GetCapabilitiesAsync(TestContext.Current.CancellationToken);

        // Assert: nothing is kept, so the second call asks again.
        asked.Count.ShouldBe(2);
        asked[0].Stream.ShouldBe("$ce-orders");
        capabilities.DefaultPositionKind.ShouldBe(StreamPositionKind.Sequence);
        capabilities.SupportedPositionKinds.ShouldBe([StreamPositionKind.Sequence, StreamPositionKind.Ordinal]);
        (capabilities.CanAppend, capabilities.CanArchive, capabilities.CanDelete).ShouldBe((false, true, false));
    }
}
