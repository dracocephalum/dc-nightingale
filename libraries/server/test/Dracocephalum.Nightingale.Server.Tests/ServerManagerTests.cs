using Dracocephalum.Nightingale.Server.Auth;
using FakeItEasy;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

public sealed class ServerManagerTests
{
    private readonly ITenantStores _stores = A.Fake<ITenantStores>(options => options.Strict());
    private readonly IStreamStore _store = A.Fake<IStreamStore>(options => options.Strict());
    private readonly FakeTail _tail = new();
    private readonly TestOptions _options = new();

    public ServerManagerTests()
    {
        A.CallTo(() => _stores.GetStreams(TenantScope.Default)).Returns(_store);
        A.CallTo(() => _stores.SupportsAllTenants).Returns(true);
    }

    [Fact]
    public void Describe_ShouldSayWhatTheHostAndTheStoreHave()
    {
        // Arrange
        A.CallTo(() => _store.OrdinalsEnabled).Returns(true);
        A.CallTo(() => _stores.GetTail(TenantScope.Default)).Returns(_tail);
        _options.Auth.Enabled = true;
        var sut = new ServerManager(_options, _stores);

        // Act
        var described = sut.Describe();

        // Assert
        described.Version.ShouldNotBeNullOrWhiteSpace();
        (described.AuthenticationRequired, described.SupportsAllTenants, described.OrdinalsEnabled, described.NumberingStopped).ShouldBe((true, true, true, null));
    }

    [Fact]
    public void Describe_WhenTheSequencerStopped_ShouldSayWhy()
    {
        // Arrange
        var stopped = new OrdinalSequencerFaultedException("the batch timed out");
        A.CallTo(() => _store.OrdinalsEnabled).Returns(true);
        A.CallTo(() => _stores.GetTail(TenantScope.Default)).Returns(_tail);
        _tail.NumberingStopped = stopped;
        var sut = new ServerManager(_options, _stores);

        // Act
        var described = sut.Describe();

        // Assert
        described.NumberingStopped.ShouldBeSameAs(stopped);
    }

    [Fact]
    public void Describe_WhenTheStoreHasNoOrdinals_ShouldNotAskForTheSequencer()
    {
        // Arrange: the strict fake refuses a call for the tail.
        A.CallTo(() => _store.OrdinalsEnabled).Returns(false);
        var sut = new ServerManager(_options, _stores);

        // Act
        var described = sut.Describe();

        // Assert
        (described.OrdinalsEnabled, described.NumberingStopped).ShouldBe((false, null));
    }

    [Fact]
    public void Describe_WhenTheHostRegisteredNoOptions_ShouldSayAuthenticationIsNotRequired()
    {
        // Arrange
        A.CallTo(() => _store.OrdinalsEnabled).Returns(false);
        var sut = new ServerManager(null, _stores);

        // Act
        var described = sut.Describe();

        // Assert
        described.AuthenticationRequired.ShouldBeFalse();
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }
}
