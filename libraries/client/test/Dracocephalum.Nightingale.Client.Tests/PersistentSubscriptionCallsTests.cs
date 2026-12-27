using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Client.Tests;

/// <summary>Creating and deleting a persistent subscription over scripted unary calls: what the client sends, and what a refusal becomes.</summary>
public sealed class PersistentSubscriptionCallsTests
{
    [Fact]
    public async Task CreateAsync_WhenNoSettingsAreGiven_ShouldSendTheDefaults()
    {
        // Arrange
        var asked = new List<CreateRequest>();
        await using var sut = new NightingaleClient(FakeUnaryCall.Answering(asked, new CreateResponse()));

        // Act
        await sut.GetStream("orders-1").GetPersistentSubscription("billing").CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        asked.ShouldHaveSingleItem().ShouldBe(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = PersistentSubscriptionSettings.Default.ToWire() });
    }

    [Fact]
    public async Task CreateAsync_ShouldSendTheSettingsGiven()
    {
        // Arrange
        var asked = new List<CreateRequest>();
        await using var sut = new NightingaleClient(FakeUnaryCall.Answering(asked, new CreateResponse()));
        var settings = PersistentSubscriptionSettings.Default with { MaxRetryCount = 0, MaxSubscriberCount = 3 };

        // Act
        await sut.GetStream("$ce-orders").GetPersistentSubscription("billing").CreateAsync(settings, TestContext.Current.CancellationToken);

        // Assert: a zero is a setting, and is sent as one.
        var sent = asked.ShouldHaveSingleItem().Settings;
        sent.HasMaxRetryCount.ShouldBeTrue();
        (sent.MaxRetryCount, sent.MaxSubscriberCount).ShouldBe((0, 3));
    }

    [Fact]
    public async Task CreateAsync_WhenThePersistentSubscriptionExists_ShouldThrowNamingIt()
    {
        // Arrange
        await using var sut = new NightingaleClient(FakeUnaryCall.Failing<CreateRequest, CreateResponse>(FakeUnaryCall.Failure(StatusCode.AlreadyExists, "PERSISTENT_SUBSCRIPTION_EXISTS", ("stream", "orders-1"), ("persistent_subscription", "billing"))));

        // Act
        var exists = await Should.ThrowAsync<PersistentSubscriptionExistsException>(() => sut.GetStream("orders-1").GetPersistentSubscription("billing").CreateAsync(cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        (exists.Stream, exists.PersistentSubscription).ShouldBe(("orders-1", "billing"));
    }

    [Fact]
    public async Task DeleteAsync_ShouldNameTheStreamAndThePersistentSubscription()
    {
        // Arrange
        var asked = new List<DeletePersistentSubscriptionRequest>();
        await using var sut = new NightingaleClient(FakeUnaryCall.Answering(asked, new DeletePersistentSubscriptionResponse()));

        // Act
        await sut.GetStream("orders-1").GetPersistentSubscription("billing").DeleteAsync(TestContext.Current.CancellationToken);

        // Assert
        asked.ShouldHaveSingleItem().ShouldBe(new DeletePersistentSubscriptionRequest { Stream = "orders-1", Name = "billing" });
    }

    [Fact]
    public async Task DeleteAsync_WhenThereIsNoSuchPersistentSubscription_ShouldThrowNamingIt()
    {
        // Arrange
        await using var sut = new NightingaleClient(FakeUnaryCall.Failing<DeletePersistentSubscriptionRequest, DeletePersistentSubscriptionResponse>(FakeUnaryCall.Failure(StatusCode.NotFound, "PERSISTENT_SUBSCRIPTION_NOT_FOUND", ("stream", "orders-1"), ("persistent_subscription", "billing"))));

        // Act
        var missing = await Should.ThrowAsync<PersistentSubscriptionNotFoundException>(() => sut.GetStream("orders-1").GetPersistentSubscription("billing").DeleteAsync(TestContext.Current.CancellationToken));

        // Assert
        (missing.Stream, missing.PersistentSubscription).ShouldBe(("orders-1", "billing"));
    }
}
