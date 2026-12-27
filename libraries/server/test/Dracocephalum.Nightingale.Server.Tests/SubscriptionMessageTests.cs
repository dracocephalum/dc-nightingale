using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

public sealed class SubscriptionMessageTests
{
    private static readonly Guid Subscription = Guid.NewGuid();

    public static TheoryData<StreamPositionKind, StreamPosition> Positions => new()
    {
        { StreamPositionKind.Sequence, StreamPosition.Sequence.From(42) },
        { StreamPositionKind.Revision, StreamPosition.Revision.From(7) },
        { StreamPositionKind.Ordinal, StreamPosition.Ordinal.From(3) },
    };

    [Theory]
    [MemberData(nameof(Positions))]
    public void GetPosition_OfAParkedMessage_ShouldBeItsNumberOfTheKind(StreamPositionKind kind, StreamPosition expected)
    {
        // Arrange
        var sut = new SubscriptionParkedMessage(Subscription, 42, 7, 3, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);

        // Act
        var position = sut.GetPosition(kind);

        // Assert
        position.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public void GetPosition_OfAnOutboxMessage_ShouldBeItsNumberOfTheKind(StreamPositionKind kind, StreamPosition expected)
    {
        // Arrange
        var sut = new SubscriptionOutboxMessage(Subscription, 42, 7, 3, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);

        // Act
        var position = sut.GetPosition(kind);

        // Assert
        position.ShouldBe(expected);
    }

    [Fact]
    public void GetPosition_ByOrdinalWhenTheMessageHasNone_ShouldThrowNamingItsSequence()
    {
        // Arrange
        var parked = new SubscriptionParkedMessage(Subscription, 42, 7, null, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);
        var queued = new SubscriptionOutboxMessage(Subscription, 42, 7, null, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);

        // Act & Assert
        Should.Throw<InvalidOperationException>(() => parked.GetPosition(StreamPositionKind.Ordinal)).Message.ShouldContain("42");
        Should.Throw<InvalidOperationException>(() => queued.GetPosition(StreamPositionKind.Ordinal)).Message.ShouldContain("42");
    }

    [Fact]
    public void GetPosition_OfNoStatedKind_ShouldThrow()
    {
        // Arrange
        var parked = new SubscriptionParkedMessage(Subscription, 42, 7, 3, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);
        var queued = new SubscriptionOutboxMessage(Subscription, 42, 7, 3, Guid.NewGuid(), "poison", 2, DateTimeOffset.UnixEpoch);

        // Act & Assert
        Should.Throw<ArgumentException>(() => parked.GetPosition(StreamPositionKind.Any));
        Should.Throw<ArgumentException>(() => queued.GetPosition(StreamPositionKind.Any));
    }
}
