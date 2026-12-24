using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

/// <summary>A stream's range: two positions of one stated kind, neither an end, and equal by its two positions.</summary>
public sealed class StreamRangeTests
{
    [Fact]
    public void From_ShouldMakeBothPositionsOfTheKind()
    {
        // Act
        var sut = StreamRange.From(StreamPositionKind.Ordinal, 0, 7);

        // Assert
        sut.Kind.ShouldBe(StreamPositionKind.Ordinal);
        sut.First.ShouldBe(StreamPosition.Ordinal.From(0));
        sut.Last.ShouldBe(StreamPosition.Ordinal.From(7));
        sut.ToString().ShouldBe("Ordinal 0 to 7");
    }

    [Fact]
    public void Constructor_WhenTheFirstIsBeyondTheLast_ShouldTakeIt()
    {
        // Arrange: a stream whose metadata hides every event begins beyond its end.
        var first = StreamPosition.Revision.From(5);
        var last = StreamPosition.Revision.From(4);

        // Act
        var sut = new StreamRange(first, last);

        // Assert
        (sut.First.Value, sut.Last.Value).ShouldBe((5, 4));
    }

    [Fact]
    public void Constructor_WhenTheKindsDifferOrNoneIsStated_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentException>(() => new StreamRange(StreamPosition.Revision.From(0), StreamPosition.Sequence.From(4)));
        Should.Throw<ArgumentException>(() => new StreamRange(StreamPosition.From(0), StreamPosition.From(4)));
        Should.Throw<ArgumentException>(() => StreamRange.From(StreamPositionKind.Any, 0, 4));
    }

    [Fact]
    public void Constructor_WhenAPositionIsAnEnd_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentException>(() => new StreamRange(StreamPosition.Revision.Start, StreamPosition.Revision.End));
    }

    [Fact]
    public void Equals_ShouldBeByKindAndBothPositions()
    {
        // Act & Assert
        StreamRange.From(StreamPositionKind.Revision, 0, 4).ShouldBe(StreamRange.From(StreamPositionKind.Revision, 0, 4));
        StreamRange.From(StreamPositionKind.Revision, 0, 4).ShouldNotBe(StreamRange.From(StreamPositionKind.Sequence, 0, 4));
        StreamRange.From(StreamPositionKind.Revision, 0, 4).ShouldNotBe(StreamRange.From(StreamPositionKind.Revision, 0, 5));
    }

    [Theory]
    [InlineData("orders-1", StreamPositionKind.Revision)]
    [InlineData("$$orders-1", StreamPositionKind.Revision)]
    [InlineData("$all", StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Sequence)]
    [InlineData("$streams", StreamPositionKind.Sequence)]
    public void GetPositionKind_ShouldBeRevisionsForAPlainStreamAndSequencePositionsOtherwise(string stream, StreamPositionKind expected)
    {
        // Act & Assert
        StreamNames.GetPositionKind(stream).ShouldBe(expected);
    }
}
