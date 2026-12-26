using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

public sealed class StreamStateTests
{
    public static TheoryData<long, StreamState> Named => new()
    {
        { -1, StreamState.NoStream },
        { -2, StreamState.Any },
        { -4, StreamState.StreamExists },
    };

    [Fact]
    public void StreamRevision_WhenNegative_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => StreamState.StreamRevision(-1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(41)]
    public void StreamRevision_WhenZeroOrMore_ShouldHoldTheRevision(long revision)
    {
        // Act
        var sut = StreamState.StreamRevision(revision);

        // Assert
        sut.HasRevision.ShouldBeTrue();
        sut.Revision.ShouldBe(revision);
        sut.ToInt64().ShouldBe(revision);
    }

    [Theory]
    [MemberData(nameof(Named))]
    public void FromInt64_WhenTheValueOfANamedState_ShouldBeThatState(long value, StreamState expected)
    {
        // Act
        var sut = StreamState.FromInt64(value);

        // Assert
        sut.ShouldBe(expected);
        sut.HasRevision.ShouldBeFalse();
        sut.Revision.ShouldBeNull();
        sut.ToInt64().ShouldBe(value);
    }

    [Fact]
    public void FromInt64_WhenZeroOrMore_ShouldBeThatRevision()
    {
        // Act
        var sut = StreamState.FromInt64(7);

        // Assert
        sut.ShouldBe(StreamState.StreamRevision(7));
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(-5)]
    [InlineData(long.MinValue)]
    public void FromInt64_WhenNeitherARevisionNorANamedState_ShouldThrow(long value)
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => StreamState.FromInt64(value));
    }

    [Fact]
    public void ImplicitFromInt64_WhenZeroOrMore_ShouldBeThatRevision()
    {
        // Act
        StreamState sut = 7;

        // Assert
        sut.ShouldBe(StreamState.StreamRevision(7));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-2)]
    [InlineData(-4)]
    [InlineData(-3)]
    public void ImplicitFromInt64_WhenNegative_ShouldThrowEvenForTheValueOfANamedState(long value)
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() =>
        {
            StreamState sut = value;
            return sut;
        });
    }

    [Fact]
    public void ImplicitFromStreamPosition_WhenARevision_ShouldBeThatRevision()
    {
        // Act
        StreamState sut = StreamPosition.Revision.From(7);

        // Assert
        sut.ShouldBe(StreamState.StreamRevision(7));
    }

    [Fact]
    public void FromStreamPosition_WhenOfNoStatedKind_ShouldBeThatRevision()
    {
        // Act
        var sut = StreamState.FromStreamPosition(StreamPosition.From(7));

        // Assert
        sut.ShouldBe(StreamState.StreamRevision(7));
    }

    [Fact]
    public void FromStreamPosition_WhenASequencePosition_ShouldThrowNamingBothKinds()
    {
        // Act
        var exception = Should.Throw<ArgumentException>(() => StreamState.FromStreamPosition(StreamPosition.Sequence.From(7)));

        // Assert
        exception.Message.ShouldContain("a sequence position");
        exception.Message.ShouldContain("a revision");
    }

    [Fact]
    public void FromStreamPosition_WhenAnOrdinal_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentException>(() => StreamState.FromStreamPosition(StreamPosition.Ordinal.From(7)));
    }

    [Fact]
    public void FromStreamPosition_WhenAnEnd_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentException>(() => StreamState.FromStreamPosition(StreamPosition.Revision.End));
        Should.Throw<ArgumentException>(() => StreamState.FromStreamPosition(StreamPosition.End));
    }

    [Theory]
    [InlineData(-1, "NoStream")]
    [InlineData(-2, "Any")]
    [InlineData(-4, "StreamExists")]
    [InlineData(7, "7")]
    public void ToString_ShouldNameTheStateOrGiveTheRevision(long value, string expected)
    {
        // Arrange
        var sut = StreamState.FromInt64(value);

        // Act
        var text = sut.ToString();

        // Assert
        text.ShouldBe(expected);
    }
}
