using Dracocephalum.Nightingale.Server.Auth;
using FakeItEasy;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>The stores of a host that keeps one tenant: every scope gets the one store and the one tail, and the wildcard gets no persistent subscriptions.</summary>
public sealed class TenantStoresTests
{
    private readonly IStreamStore _streams = A.Fake<IStreamStore>();
    private readonly IPersistentSubscriptionRepository _subscriptions = A.Fake<IPersistentSubscriptionRepository>();
    private readonly IStoreTail _tail = A.Fake<IStoreTail>();

    [Fact]
    public void GetStreams_ShouldHandEveryScopeTheOneStore()
    {
        // Arrange
        var sut = new TenantStores(_streams, _subscriptions, _tail);

        // Act & Assert
        sut.GetStreams(TenantScope.Default).ShouldBeSameAs(_streams);
        sut.GetStreams(TenantScope.OfStoreTenant("7")).ShouldBeSameAs(_streams);
        sut.GetStreams(TenantScope.AllTenants).ShouldBeSameAs(_streams);
        sut.GetPersistentSubscriptions(TenantScope.OfStoreTenant("7")).ShouldBeSameAs(_subscriptions);
        sut.SupportsAllTenants.ShouldBeTrue();
    }

    [Fact]
    public void GetTail_ShouldHandEveryScopeTheOneTail()
    {
        // Arrange
        var sut = new TenantStores(_streams, _subscriptions, _tail);

        // Act & Assert
        sut.GetTail(TenantScope.Default).ShouldBeSameAs(_tail);
        sut.GetTail(TenantScope.OfStoreTenant("7")).ShouldBeSameAs(_tail);
        sut.GetTail(TenantScope.AllTenants).ShouldBeSameAs(_tail);
    }

    [Fact]
    public void GetPersistentSubscriptionsOrGetTail_UnderTheWildcardOrWithoutOne_ShouldRefuse()
    {
        // Arrange
        var sut = new TenantStores(_streams, _subscriptions, _tail);
        var without = new TenantStores(_streams);

        // Act & Assert
        Should.Throw<ArgumentException>(() => sut.GetPersistentSubscriptions(TenantScope.AllTenants)).Message.ShouldContain("wildcard");
        Should.Throw<InvalidOperationException>(() => without.GetPersistentSubscriptions(TenantScope.Default));
        Should.Throw<InvalidOperationException>(() => without.GetTail(TenantScope.Default));
    }
}
