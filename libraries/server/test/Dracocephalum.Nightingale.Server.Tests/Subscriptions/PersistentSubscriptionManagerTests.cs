using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Subscriptions;
using FakeItEasy;
using Microsoft.AspNetCore.Hosting.Server;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Subscriptions;

/// <summary>
/// The manager over fakes of both stores, with no transport: who may call it, what it refuses
/// with, and what it hands back. What a call looks like on the wire is the service's tests.
/// </summary>
public sealed class PersistentSubscriptionManagerTests
{
    private static readonly NightingalePrincipal Ops = new("ops", CredentialRole.Ops, null, "Basic");

    private static readonly DateTimeOffset Created = new(2026, 9, 21, 8, 0, 0, TimeSpan.Zero);

    private readonly IStreamStore _store = A.Fake<IStreamStore>(options => options.Strict());
    private readonly IPersistentSubscriptionRepository _subscriptions = A.Fake<IPersistentSubscriptionRepository>();
    private readonly FakeTail _tail = new();
    private readonly PersistentSubscriptionRegistry _registry = new();

    public PersistentSubscriptionManagerTests()
    {
        A.CallTo(() => _subscriptions.LeaseHolderAsync(A<string>._, A<CancellationToken>._)).Returns((LeaseHolder?)null);
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>._, A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).Returns((LeaseHolder?)null);
        A.CallTo(() => _subscriptions.DueAsync(A<Guid>._, A<DateTimeOffset>._, A<CancellationToken>._)).Returns(new List<SubscriptionOutboxMessage>());
        A.CallTo(() => _subscriptions.SaveLiveAsync(A<Guid>._, A<PersistentSubscriptionLive?>._, A<string>._, A<CancellationToken>._)).Returns(true);
    }

    [Fact]
    public async Task CreateAsync_ShouldNeedTheOpsRole()
    {
        // Arrange
        var user = new NightingalePrincipal("reader", CredentialRole.User, null, "Basic");

        // Act
        var denied = await Should.ThrowAsync<AccessDeniedException>(async () => await As(user).CreateAsync("orders-1", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken));

        // Assert
        denied.Required.ShouldBe(CredentialRole.Ops);
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateAsync_ShouldGiveTheSubscriptionAsItWasStoredCountingInTheStreamsOwnKind()
    {
        // Act
        var created = await As(Ops).CreateAsync("$all", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken);

        // Assert
        created.Stream.ShouldBe("$all");
        created.Name.ShouldBe("billing");
        created.Checkpoint.ShouldBeNull();
        created.Settings.Start.Kind.ShouldBe(StreamPositionKind.Sequence);
        A.CallTo(() => _subscriptions.CreateAsync(created, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenThereIsNone_ShouldCreateItAndSaySo()
    {
        // Act
        var created = await As(Ops).CreateIfNotExistsAsync("orders-1", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeTrue();
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>.That.Matches(definition => definition.Stream == "orders-1" && definition.Name == "billing"), A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _subscriptions.GetAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenOneIsThereUnderTheSameSettings_ShouldLeaveItAndSayItWasThere()
    {
        // Arrange: the store refuses the create, and the subscription it holds is by ordinal where the caller stated no kind.
        var settings = PersistentSubscriptionSettings.Default with { Start = 7, MaxRetryCount = 3 };
        A.CallTo(() => _store.OrdinalsEnabled).Returns(true);
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Throws(new PersistentSubscriptionExistsException("$ce-orders", "billing"));
        A.CallTo(() => _subscriptions.GetAsync("$ce-orders", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionDefinition("$ce-orders", "billing", settings with { Start = StreamPosition.Ordinal.From(7) }));

        // Act
        var created = await As(Ops).CreateIfNotExistsAsync("$ce-orders", "billing", settings, TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeFalse();
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(A<Guid>._, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenOneIsThereUnderOtherSettings_ShouldRefuseNamingWhatDiffersAndChangeNothing()
    {
        // Arrange
        Define("orders-1", PersistentSubscriptionSettings.Default with { MaxRetryCount = 3, BufferSize = 20 });
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Throws(new PersistentSubscriptionExistsException("orders-1", "billing"));

        // Act
        var refusal = await Should.ThrowAsync<PersistentSubscriptionExistsException>(async () => await As(Ops).CreateIfNotExistsAsync("orders-1", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken));

        // Assert
        (refusal.Stream, refusal.PersistentSubscription).ShouldBe(("orders-1", "billing"));
        refusal.DifferingSettings.ShouldBe([nameof(PersistentSubscriptionSettings.MaxRetryCount), nameof(PersistentSubscriptionSettings.BufferSize)]);
        refusal.Message.ShouldContain("MaxRetryCount, BufferSize");
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(A<Guid>._, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenTheOneThereIsDeletedBeforeItIsRead_ShouldCreateItOnTheSecondTurn()
    {
        // Arrange
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._))
            .Throws(new PersistentSubscriptionExistsException("orders-1", "billing")).Once().Then.Returns(Task.CompletedTask);
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns((PersistentSubscriptionDefinition?)null);

        // Act
        var created = await As(Ops).CreateIfNotExistsAsync("orders-1", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeTrue();
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_OnAStreamThatTakesNoPersistentSubscription_ShouldRefuseAsACreateDoes()
    {
        // Act & Assert
        await Should.ThrowAsync<StreamOperationNotSupportedException>(async () => await As(Ops).CreateIfNotExistsAsync("$$orders-1", "billing", PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken));
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteIfExistsAsync_ShouldSayWhetherThereWasOneToDelete(bool existed)
    {
        // Arrange
        A.CallTo(() => _subscriptions.DeleteAsync("orders-1", "billing", A<CancellationToken>._)).Returns(existed);

        // Act
        var deleted = await As(Ops).DeleteIfExistsAsync("orders-1", "billing", TestContext.Current.CancellationToken);

        // Assert
        deleted.ShouldBe(existed);
    }

    [Fact]
    public async Task CreateAsync_ByOrdinalOnAStoreWithoutOrdinals_ShouldRefuseNamingTheStream()
    {
        // Arrange
        A.CallTo(() => _store.OrdinalsEnabled).Returns(false);
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Ordinal.Start };

        // Act
        var refusal = await Should.ThrowAsync<OrdinalsNotEnabledException>(async () => await As(Ops).CreateAsync("$ce-orders", "billing", settings, TestContext.Current.CancellationToken));

        // Assert
        refusal.Stream.ShouldBe("$ce-orders");
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateAsync_WithASettingOutOfRange_ShouldRefuseTheArgumentNamingTheSetting()
    {
        // Arrange
        var settings = PersistentSubscriptionSettings.Default with { BufferSize = 0 };

        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).CreateAsync("orders-1", "billing", settings, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldBe("Persistent subscription settings: BufferSize is out of range.");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task CreateAsync_WithABlankName_ShouldRefuseTheArgument(string name)
    {
        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).CreateAsync("orders-1", name, PersistentSubscriptionSettings.Default, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldContain("1 to 250 characters");
    }

    [Fact]
    public async Task UpdateAsync_ShouldChangeWhatIsStatedAndKeepTheRest()
    {
        // Arrange
        var definition = Define("orders-1");
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).Returns(true);
        var change = new PersistentSubscriptionSettingsChange { MaxRetryCount = 0, ConsumerStrategy = ConsumerStrategy.Pinned };

        // Act
        var settings = await As(Ops).UpdateAsync("orders-1", "billing", change, TestContext.Current.CancellationToken);

        // Assert
        settings.ShouldBe(definition.Settings with { MaxRetryCount = 0, ConsumerStrategy = ConsumerStrategy.Pinned });
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, settings, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task UpdateAsync_StatingAnotherStartThanTheSubscriptionHas_ShouldRefuseTheArgument()
    {
        // Arrange
        var definition = Define("orders-1");
        var same = new PersistentSubscriptionSettingsChange { Start = definition.Settings.Start };
        var other = new PersistentSubscriptionSettingsChange { Start = StreamPosition.From(7) };
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).Returns(true);

        // Act
        var kept = await As(Ops).UpdateAsync("orders-1", "billing", same, TestContext.Current.CancellationToken);
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).UpdateAsync("orders-1", "billing", other, TestContext.Current.CancellationToken));

        // Assert
        kept.ShouldBe(definition.Settings);
        refusal.Message.ShouldContain("fixed when it is created");
    }

    [Fact]
    public async Task UpdateAsync_WhenAnotherInstanceRunsTheSubscription_ShouldRefuseNamingTheOwnerAndWhereItIs()
    {
        // Arrange
        var definition = Define("orders-1");
        var address = new Uri("https://node-b.example:2113");
        A.CallTo(() => _subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), A<CancellationToken>._)).Returns(new LeaseHolder("node-b", address));

        // Act
        var refusal = await Should.ThrowAsync<PersistentSubscriptionOwnedElsewhereException>(async () => await As(Ops).UpdateAsync("orders-1", "billing", new PersistentSubscriptionSettingsChange(), TestContext.Current.CancellationToken));

        // Assert
        refusal.Stream.ShouldBe("orders-1");
        refusal.PersistentSubscription.ShouldBe("billing");
        refusal.Owner.ShouldBe("node-b");
        refusal.Address.ShouldBe(address);
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(A<Guid>._, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteAsync_WhenThereIsNoSuchSubscription_ShouldRefuseNamingIt()
    {
        // Arrange
        A.CallTo(() => _subscriptions.DeleteAsync("orders-1", "billing", A<CancellationToken>._)).Returns(false);

        // Act
        var refusal = await Should.ThrowAsync<PersistentSubscriptionNotFoundException>(async () => await As(Ops).DeleteAsync("orders-1", "billing", TestContext.Current.CancellationToken));

        // Assert
        refusal.Stream.ShouldBe("orders-1");
        refusal.PersistentSubscription.ShouldBe("billing");
    }

    [Fact]
    public async Task DescribeAsync_WhenNoInstanceRunsTheSubscription_ShouldGiveWhatTheStoreHoldsAndWhereTheStreamEnds()
    {
        // Arrange
        var summary = new PersistentSubscriptionSummary(new PersistentSubscriptionDefinition("$all", "billing", PersistentSubscriptionSettings.Default, 12), Created, 2, 1, null);
        A.CallTo(() => _subscriptions.DescribeAsync("$all", "billing", A<CancellationToken>._)).Returns(summary);
        _tail.Advance(40);

        // Act
        var described = await As(Ops).DescribeAsync("$all", "billing", TestContext.Current.CancellationToken);

        // Assert
        described.Summary.ShouldBeSameAs(summary);
        described.IsLiveFromOwner.ShouldBeFalse();
        described.LastKnownPosition.ShouldBe(StreamPosition.Sequence.From(40));
    }

    [Fact]
    public async Task DescribeAsync_WhenAnotherInstanceRunsTheSubscription_ShouldSendTheCallerThereOnlyWhereItCanBeReached()
    {
        // Arrange
        var definition = new PersistentSubscriptionDefinition("$all", "billing", PersistentSubscriptionSettings.Default, 12);
        var live = new PersistentSubscriptionLive(Created, 3, 0, 10, 12, null, null, Created);
        var address = new Uri("https://node-b.example:2113");
        A.CallTo(() => _subscriptions.DescribeAsync("$all", "reachable", A<CancellationToken>._)).Returns(new PersistentSubscriptionSummary(definition, Created, 0, 0, new LeaseHolder("node-b", address), live));
        A.CallTo(() => _subscriptions.DescribeAsync("$all", "unreachable", A<CancellationToken>._)).Returns(new PersistentSubscriptionSummary(definition, Created, 0, 0, new LeaseHolder("node-b", null), live));

        // Act
        var refusal = await Should.ThrowAsync<PersistentSubscriptionOwnedElsewhereException>(async () => await As(Ops).DescribeAsync("$all", "reachable", TestContext.Current.CancellationToken));
        var described = await As(Ops).DescribeAsync("$all", "unreachable", TestContext.Current.CancellationToken);

        // Assert
        refusal.Address.ShouldBe(address);
        described.Summary.Live.ShouldBeSameAs(live);
        described.IsLiveFromOwner.ShouldBeFalse();
    }

    [Fact]
    public async Task ListAsync_ShouldGiveEachSubscriptionAsItsRowHasItWithoutLookingUpWhereItsStreamEnds()
    {
        // Arrange
        var summary = new PersistentSubscriptionSummary(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default, 12), Created, 0, 0, new LeaseHolder("node-b", null));
        A.CallTo(() => _subscriptions.ListAsync(null, A<CancellationToken>._)).Returns([summary]);

        // Act
        var listed = await As(Ops).ListAsync(null, TestContext.Current.CancellationToken);

        // Assert: the stream store is strict, so a read of it would have failed the call.
        var described = listed.ShouldHaveSingleItem();
        described.Summary.ShouldBeSameAs(summary);
        described.IsLiveFromOwner.ShouldBeFalse();
        described.LastKnownPosition.ShouldBeNull();
    }

    [Fact]
    public async Task ReplayParkedAsync_WhenNoMessageIsParkedAtThePosition_ShouldRefuseNamingThePosition()
    {
        // Arrange
        var definition = Define("orders-1");
        A.CallTo(() => _subscriptions.ReplayAsync(definition.Id, StreamPosition.Revision.From(9), A<DateTimeOffset>._, A<CancellationToken>._)).Returns(0);

        // Act
        var refusal = await Should.ThrowAsync<ParkedMessageNotFoundException>(async () => await As(Ops).ReplayParkedAsync("orders-1", "billing", 9, null, TestContext.Current.CancellationToken));

        // Assert
        refusal.Stream.ShouldBe("orders-1");
        refusal.PersistentSubscription.ShouldBe("billing");
        refusal.Position.ShouldBe(StreamPosition.Revision.From(9));
    }

    [Fact]
    public async Task ReplayParkedAsync_BeforeAPosition_ShouldMoveThoseMessagesAndSayHowMany()
    {
        // Arrange
        var definition = Define("orders-1");
        A.CallTo(() => _subscriptions.ReplayBeforeAsync(definition.Id, StreamPosition.Revision.From(9), A<DateTimeOffset>._, A<CancellationToken>._)).Returns(4);

        // Act
        var replayed = await As(Ops).ReplayParkedAsync("orders-1", "billing", null, StreamPosition.Revision.From(9), TestContext.Current.CancellationToken);

        // Assert
        replayed.ShouldBe(4);
    }

    [Fact]
    public async Task SkipParkedAsync_NamingBothOnePositionAndThoseBeforeOne_ShouldRefuseTheArgument()
    {
        // Arrange
        Define("orders-1");

        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).SkipParkedAsync("orders-1", "billing", 3, 9, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldContain("not both");
        A.CallTo(() => _subscriptions.SkipAsync(A<Guid>._, A<StreamPosition?>._, A<StreamPosition?>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task SkipParkedAsync_InAnotherKindOfPositionThanTheSubscriptionCountsIn_ShouldRefuseTheArgument()
    {
        // Arrange
        Define("orders-1");

        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).SkipParkedAsync("orders-1", "billing", StreamPosition.Sequence.From(3), null, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldContain("Revision, not Sequence");
    }

    [Fact]
    public async Task ListParkedAsync_ShouldGiveThePageAndTheKindOfPositionItIsOrderedBy()
    {
        // Arrange
        var definition = Define("$ce-orders");
        var parked = new List<SubscriptionParkedMessage>();
        A.CallTo(() => _subscriptions.ListParkedAsync(definition.Id, StreamPosition.Sequence.From(6), PersistentSubscriptionManager.DefaultPageSize, A<CancellationToken>._)).Returns(parked);

        // Act
        var page = await As(Ops).ListParkedAsync("$ce-orders", "billing", 5, 0, TestContext.Current.CancellationToken);

        // Assert
        page.PositionKind.ShouldBe(StreamPositionKind.Sequence);
        page.Messages.ShouldBeSameAs(parked);
    }

    [Fact]
    public async Task ListParkedAsync_WithNoPositionReached_ShouldStartAtTheStartOfTheSubscriptionsKind()
    {
        // Arrange
        var definition = Define("orders-1");
        var parked = new List<SubscriptionParkedMessage>();
        A.CallTo(() => _subscriptions.ListParkedAsync(definition.Id, StreamPosition.Revision.Start, 10, A<CancellationToken>._)).Returns(parked);

        // Act
        var page = await As(Ops).ListParkedAsync("orders-1", "billing", null, 10, TestContext.Current.CancellationToken);

        // Assert
        page.PositionKind.ShouldBe(StreamPositionKind.Revision);
        page.Messages.ShouldBeSameAs(parked);
    }

    [Fact]
    public async Task ListOutboxAsync_AfterAPositionOfAnotherKindThanTheSubscriptionCountsIn_ShouldRefuseTheArgument()
    {
        // Arrange
        Define("orders-1");

        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).ListOutboxAsync("orders-1", "billing", StreamPosition.Sequence.From(3), 10, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldContain("Revision");
        A.CallTo(() => _subscriptions.ListOutboxAsync(A<Guid>._, A<StreamPosition>._, A<int>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task ListOutboxAsync_AskingForMoreThanAPageHolds_ShouldRefuseTheArgument()
    {
        // Arrange
        Define("orders-1");

        // Act
        var refusal = await Should.ThrowAsync<ArgumentException>(async () => await As(Ops).ListOutboxAsync("orders-1", "billing", null, PersistentSubscriptionManager.MaxPageSize + 1, TestContext.Current.CancellationToken));

        // Assert
        refusal.Message.ShouldContain("at most 1000");
    }

    [Fact]
    public async Task ConnectAsync_WhenThePersistentSubscriptionIsMissing_ShouldRefuseAndTakeNoLease()
    {
        // Arrange
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns((PersistentSubscriptionDefinition?)null);

        // Act
        var missing = await Should.ThrowAsync<PersistentSubscriptionNotFoundException>(async () => await As(Ops).ConnectAsync("orders-1", "billing", null, TestContext.Current.CancellationToken));

        // Assert
        missing.PersistentSubscription.ShouldBe("billing");
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>._, A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task ConnectAsync_WhenAnotherInstanceHoldsTheLease_ShouldRefuseNamingItAndLeaveNoSeatBehind()
    {
        // Arrange
        Define("orders-1");
        var elsewhere = new LeaseHolder("another", new Uri("https://node-2.example:5001"));
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>._, A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).Returns(elsewhere);

        // Act: twice, so that a seat the first left behind would show as a wait that never ends.
        var first = await Should.ThrowAsync<PersistentSubscriptionOwnedElsewhereException>(async () => await As(Ops).ConnectAsync("orders-1", "billing", null, TestContext.Current.CancellationToken));
        var second = await Should.ThrowAsync<PersistentSubscriptionOwnedElsewhereException>(async () => await As(Ops).ConnectAsync("orders-1", "billing", null, TestContext.Current.CancellationToken));

        // Assert
        first.Owner.ShouldBe("another");
        first.Address.ShouldBe(elsewhere.Address);
        second.Owner.ShouldBe("another");
        A.CallTo(() => _subscriptions.ReleaseLeaseAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task ConnectAsync_ShouldRunTheSubscriptionUnderItsLeaseUntilTheLastConsumerLeaves()
    {
        // Arrange
        var definition = Define("orders-1", PersistentSubscriptionSettings.Default with { MaxSubscriberCount = 1 });
        var lease = PersistentSubscriptionDefinition.GetLeaseName(definition.Id);
        PersistentSubscriptionLive? written = null;
        A.CallTo(() => _subscriptions.SaveLiveAsync(definition.Id, A<PersistentSubscriptionLive?>.That.Matches(live => live != null), _registry.InstanceId, A<CancellationToken>._))
            .Invokes((Guid _, PersistentSubscriptionLive? live, string _, CancellationToken _) => written ??= live)
            .Returns(true);

        // Act
        var connection = await As(Ops).ConnectAsync("orders-1", "billing", null, TestContext.Current.CancellationToken);
        var full = await Should.ThrowAsync<ConsumerLimitReachedException>(async () => await As(Ops).ConnectAsync("orders-1", "billing", null, TestContext.Current.CancellationToken));
        var runningWhileConnected = _registry.Describe(definition.Id) is not null;
        await connection.DisposeAsync();
        await connection.DisposeAsync();

        // Assert
        connection.ConsumerId.ShouldNotBe(Guid.Empty);
        connection.Checkpoint.ShouldBeNull();
        connection.PositionKind.ShouldBe(StreamPositionKind.Revision);
        full.Limit.ShouldBe(1);
        runningWhileConnected.ShouldBeTrue();
        _registry.Describe(definition.Id).ShouldBeNull();
        written.ShouldNotBeNull().Consumers.ShouldHaveSingleItem().BufferSize.ShouldBe(PersistentSubscriptionManager.DefaultConsumerBufferSize);
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(lease, _registry.InstanceId, A<Uri?>._, PersistentSubscriptionManager.LeaseDuration, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _subscriptions.SaveLiveAsync(definition.Id, null, _registry.InstanceId, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _subscriptions.ReleaseLeaseAsync(lease, _registry.InstanceId, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Connection_WhenGivenMoreIdsThanOneAcknowledgementCarries_ShouldRefuseTheArgument()
    {
        // Arrange
        Define("orders-1");
        var ids = Enumerable.Range(0, PersistentSubscriptionConnection.MaxIdsPerAcknowledgement + 1).Select(_ => Guid.NewGuid()).ToList();
        await using var connection = await As(Ops).ConnectAsync("orders-1", "billing", 5, TestContext.Current.CancellationToken);

        // Act
        var acknowledged = await Should.ThrowAsync<ArgumentException>(async () => await connection.AcknowledgeAsync(ids));
        var refused = await Should.ThrowAsync<ArgumentException>(async () => await connection.RefuseAsync(ids, NackAction.Park, "no"));

        // Assert
        acknowledged.Message.ShouldContain("At most 2000 ids");
        refused.Message.ShouldContain("At most 2000 ids");
    }

    /// <summary>The manager as one call has it: made for the call, whose caller it is asked about.</summary>
    private PersistentSubscriptionManager As(NightingalePrincipal caller)
    {
        var call = new CallContext(new Authorizer());
        call.Open(caller, TenantSelection.None);
        var stores = new TenantStores(_store, _subscriptions, _tail);
        return new PersistentSubscriptionManager(call, stores, _registry, new StreamRouters(stores), new InstanceAddress(new TestOptions(), A.Fake<IServer>()), TimeProvider.System);
    }

    /// <summary>A subscription named billing that the store holds on a stream.</summary>
    private PersistentSubscriptionDefinition Define(string stream, PersistentSubscriptionSettings? settings = null)
    {
        StreamPosition end = StreamPosition.End;
        var start = end.ToKind(StreamDescriptor.Parse(stream).PositionKind);
        var definition = new PersistentSubscriptionDefinition(stream, "billing", (settings ?? PersistentSubscriptionSettings.Default) with { Start = start });
        A.CallTo(() => _subscriptions.GetAsync(stream, "billing", A<CancellationToken>._)).Returns(definition);
        return definition;
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }
}
