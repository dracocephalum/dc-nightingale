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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateIfNotExistsAsync_ShouldAskForACreateThatToleratesOneAndGiveWhetherItCreated(bool created)
    {
        // Arrange
        var asked = new List<CreateRequest>();
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, new CreateResponse { Created = created }));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act
        var result = await sut.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBe(created);
        asked.ShouldHaveSingleItem().ShouldBe(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = PersistentSubscriptionSettings.Default.ToWire(), IfNotExists = true });
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenOneIsThereUnderOtherSettings_ShouldThrowNamingWhatDiffers()
    {
        // Arrange
        var refusal = FakeUnaryCall.Failure(StatusCode.AlreadyExists, "PERSISTENT_SUBSCRIPTION_EXISTS", ("stream", "orders-1"), ("persistent_subscription", "billing"), ("differing_settings", "MaxRetryCount,BufferSize"));
        await using var client = new NightingaleClient(FakeUnaryCall.Failing<CreateRequest, CreateResponse>(refusal));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act
        var exception = await Should.ThrowAsync<PersistentSubscriptionExistsException>(() => sut.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        (exception.Stream, exception.PersistentSubscription).ShouldBe(("orders-1", "billing"));
        exception.DifferingSettings.ShouldBe(["MaxRetryCount", "BufferSize"]);
    }

    [Fact]
    public async Task CreateAsync_WhenOneIsThere_ShouldThrowWithNoSettingsNamed()
    {
        // Arrange
        var refusal = FakeUnaryCall.Failure(StatusCode.AlreadyExists, "PERSISTENT_SUBSCRIPTION_EXISTS", ("stream", "orders-1"), ("persistent_subscription", "billing"));
        await using var client = new NightingaleClient(FakeUnaryCall.Failing<CreateRequest, CreateResponse>(refusal));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act
        var exception = await Should.ThrowAsync<PersistentSubscriptionExistsException>(() => sut.CreateAsync(cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.DifferingSettings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteIfExistsAsync_ShouldAskForADeleteThatToleratesNoneAndGiveWhetherItDeleted(bool deleted)
    {
        // Arrange
        var asked = new List<DeletePersistentSubscriptionRequest>();
        await using var client = new NightingaleClient(FakeUnaryCall.Answering(asked, new DeletePersistentSubscriptionResponse { Deleted = deleted }));
        var sut = client.GetStream("orders-1").GetPersistentSubscription("billing");

        // Act
        var result = await sut.DeleteIfExistsAsync(TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBe(deleted);
        asked.ShouldHaveSingleItem().ShouldBe(new DeletePersistentSubscriptionRequest { Stream = "orders-1", Name = "billing", IfExists = true });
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
