using Dracocephalum.Nightingale.Server.Subscriptions;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Subscriptions;

public sealed class PersistentSubscriptionSettingsDifferenceTests
{
    private static readonly PersistentSubscriptionSettings Existing = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Sequence.From(42), Filter = EventTypeFilter.Prefix("Order") };

    public static TheoryData<PersistentSubscriptionSettings, string> OneSettingApart => new()
    {
        { Existing with { Start = StreamPosition.Sequence.From(43) }, nameof(PersistentSubscriptionSettings.Start) },
        { Existing with { Start = StreamPosition.Ordinal.From(42) }, nameof(PersistentSubscriptionSettings.Start) },
        { Existing with { Start = StreamPosition.End }, nameof(PersistentSubscriptionSettings.Start) },
        { Existing with { MessageTimeout = TimeSpan.FromSeconds(31) }, nameof(PersistentSubscriptionSettings.MessageTimeout) },
        { Existing with { MaxRetryCount = 11 }, nameof(PersistentSubscriptionSettings.MaxRetryCount) },
        { Existing with { CheckpointUpperBound = 1001 }, nameof(PersistentSubscriptionSettings.CheckpointUpperBound) },
        { Existing with { CheckpointAfter = TimeSpan.FromSeconds(3) }, nameof(PersistentSubscriptionSettings.CheckpointAfter) },
        { Existing with { CheckpointLowerBound = 11 }, nameof(PersistentSubscriptionSettings.CheckpointLowerBound) },
        { Existing with { BufferSize = 501 }, nameof(PersistentSubscriptionSettings.BufferSize) },
        { Existing with { MaxSubscriberCount = 1 }, nameof(PersistentSubscriptionSettings.MaxSubscriberCount) },
        { Existing with { ConsumerStrategy = ConsumerStrategy.Pinned }, nameof(PersistentSubscriptionSettings.ConsumerStrategy) },
        { Existing with { Filter = EventTypeFilter.Prefix("Payment") }, nameof(PersistentSubscriptionSettings.Filter) },
        { Existing with { Filter = StreamFilter.Prefix("Order") }, nameof(PersistentSubscriptionSettings.Filter) },
        { Existing with { Filter = null }, nameof(PersistentSubscriptionSettings.Filter) },
    };

    [Fact]
    public void Find_WhenEverySettingIsTheSame_ShouldFindNone()
    {
        // Arrange: a filter built again, so that it is another object of the same content.
        var asked = Existing with { Filter = EventTypeFilter.Prefix("Order") };

        // Act
        var differing = PersistentSubscriptionSettingsDifference.Find(asked, Existing);

        // Assert
        differing.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(OneSettingApart))]
    public void Find_WhenOneSettingDiffers_ShouldNameIt(PersistentSubscriptionSettings asked, string setting)
    {
        // Act
        var differing = PersistentSubscriptionSettingsDifference.Find(asked, Existing);

        // Assert
        differing.ShouldBe([setting]);
    }

    [Fact]
    public void Find_WhenTheStartAskedStatesNoKind_ShouldMatchASubscriptionOfAnyKind()
    {
        // Arrange
        var bySequence = Existing;
        var byOrdinal = Existing with { Start = StreamPosition.Ordinal.From(42) };
        var asked = Existing with { Start = 42 };

        // Act & Assert
        PersistentSubscriptionSettingsDifference.Find(asked, bySequence).ShouldBeEmpty();
        PersistentSubscriptionSettingsDifference.Find(asked, byOrdinal).ShouldBeEmpty();
    }

    [Fact]
    public void Find_WhenBothStartAtTheEnd_ShouldCompareAnEndWithAnEnd()
    {
        // Arrange
        var existing = Existing with { Start = StreamPosition.Sequence.End };

        // Act & Assert
        PersistentSubscriptionSettingsDifference.Find(existing with { Start = StreamPosition.End }, existing).ShouldBeEmpty();
        PersistentSubscriptionSettingsDifference.Find(existing with { Start = StreamPosition.Ordinal.End }, existing).ShouldBe([nameof(PersistentSubscriptionSettings.Start)]);
    }

    [Fact]
    public void Find_WhenATimeoutDiffersBelowAMillisecond_ShouldTakeThemAsTheSame()
    {
        // Arrange: a subscription keeps its timeouts in milliseconds.
        var asked = Existing with { MessageTimeout = Existing.MessageTimeout + TimeSpan.FromMicroseconds(400) };

        // Act
        var differing = PersistentSubscriptionSettingsDifference.Find(asked, Existing);

        // Assert
        differing.ShouldBeEmpty();
    }

    [Fact]
    public void Find_WhenSeveralSettingsDiffer_ShouldNameEachInTheOrderTheSettingsAreDeclared()
    {
        // Arrange
        var asked = Existing with { BufferSize = 1, MaxRetryCount = 1 };

        // Act
        var differing = PersistentSubscriptionSettingsDifference.Find(asked, Existing);

        // Assert
        differing.ShouldBe([nameof(PersistentSubscriptionSettings.MaxRetryCount), nameof(PersistentSubscriptionSettings.BufferSize)]);
    }
}
