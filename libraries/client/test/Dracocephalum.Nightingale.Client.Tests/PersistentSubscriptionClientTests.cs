using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using FakeItEasy;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Client.Tests;

public sealed class PersistentSubscriptionClientTests
{
    [Theory]
    [InlineData("orders-1")]
    [InlineData("$all")]
    [InlineData("$ce-orders")]
    public async Task GetPersistentSubscription_ShouldKeepBothNamesAndAskTheServerNothing(string stream)
    {
        // Arrange: a strict invoker proves no call is made.
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));

        // Act
        var sut = client.GetStream(stream).GetPersistentSubscription("billing");

        // Assert
        (sut.Stream, sut.Name).ShouldBe((stream, "billing"));
    }

    [Fact]
    public async Task GetPersistentSubscription_WhenTheNameIsEmpty_ShouldThrow()
    {
        // Arrange
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));
        var stream = client.GetStream("orders-1");

        // Act & Assert
        Should.Throw<ArgumentException>(() => stream.GetPersistentSubscription(string.Empty));
    }

    [Fact]
    public async Task ReplayParkedBeforeAsync_ShouldSendThePositionWithTheKindItStates()
    {
        // Arrange
        var asked = new List<ParkedMessagesRequest>();
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, new ReplayParkedResponse { Replayed = 4 }));
        var sut = client.GetStream("$ce-orders").GetPersistentSubscription("billing");

        // Act
        var replayed = await sut.ReplayParkedBeforeAsync(StreamPosition.Ordinal.From(9), TestContext.Current.CancellationToken);

        // Assert
        replayed.ShouldBe(4);
        asked.ShouldHaveSingleItem().ShouldBe(new ParkedMessagesRequest { Stream = "$ce-orders", Name = "billing", Before = 9, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal });
    }

    [Fact]
    public async Task SkipParkedAsync_WithNoPosition_ShouldAskForAll()
    {
        // Arrange
        var asked = new List<ParkedMessagesRequest>();
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, new SkipParkedResponse { Skipped = 2 }));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act
        var skipped = await sut.SkipParkedAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        skipped.ShouldBe(2);
        asked.ShouldHaveSingleItem().WhichCase.ShouldBe(ParkedMessagesRequest.WhichOneofCase.All);
    }

    [Fact]
    public async Task ListOutboxAsync_WhenTheLimitIsZero_ShouldThrowBeforeCalling()
    {
        // Arrange
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act & Assert
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => sut.ListOutboxAsync(limit: 0, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConnectAsync_WhenTheBufferSizeIsZero_ShouldThrowBeforeCalling()
    {
        // Arrange
        await using var client = new NightingaleClient(A.Fake<CallInvoker>(options => options.Strict()));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act & Assert
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => sut.ConnectAsync(0, TestContext.Current.CancellationToken));
    }
}
