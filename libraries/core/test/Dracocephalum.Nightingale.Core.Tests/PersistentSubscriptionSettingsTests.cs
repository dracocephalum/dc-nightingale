using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

public sealed class PersistentSubscriptionSettingsTests
{
    public static TheoryData<PersistentSubscriptionSettings, string> OutOfRange => new()
    {
        { PersistentSubscriptionSettings.Default with { MessageTimeout = TimeSpan.Zero }, nameof(PersistentSubscriptionSettings.MessageTimeout) },
        { PersistentSubscriptionSettings.Default with { MaxRetryCount = -1 }, nameof(PersistentSubscriptionSettings.MaxRetryCount) },
        { PersistentSubscriptionSettings.Default with { CheckpointUpperBound = 0 }, nameof(PersistentSubscriptionSettings.CheckpointUpperBound) },
        { PersistentSubscriptionSettings.Default with { CheckpointAfter = TimeSpan.Zero }, nameof(PersistentSubscriptionSettings.CheckpointAfter) },
        { PersistentSubscriptionSettings.Default with { CheckpointLowerBound = 0 }, nameof(PersistentSubscriptionSettings.CheckpointLowerBound) },
        { PersistentSubscriptionSettings.Default with { BufferSize = 0 }, nameof(PersistentSubscriptionSettings.BufferSize) },
        { PersistentSubscriptionSettings.Default with { MaxSubscriberCount = -1 }, nameof(PersistentSubscriptionSettings.MaxSubscriberCount) },
    };

    [Fact]
    public void Validate_WhenTheSettingsAreTheDefault_ShouldAcceptThem()
    {
        // Arrange
        var sut = PersistentSubscriptionSettings.Default;

        // Act & Assert
        Should.NotThrow(sut.Validate);
    }

    [Fact]
    public void Validate_WhenNothingIsRetried_ShouldAcceptIt()
    {
        // Arrange
        var sut = PersistentSubscriptionSettings.Default with { MaxRetryCount = 0 };

        // Act & Assert
        Should.NotThrow(sut.Validate);
    }

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public void Validate_WhenASettingIsOutOfRange_ShouldRefuseItByName(PersistentSubscriptionSettings sut, string setting)
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(sut.Validate).ParamName.ShouldBe(setting);
    }
}
