using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

/// <summary>A position and its kind: how one is made, taken for a stream's kind, compared and ordered.</summary>
public sealed class StreamPositionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(long.MaxValue)]
    public void From_WhenNegativeOrTheNumberKeptForAnEnd_ShouldThrow(long value)
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => StreamPosition.From(value));
        Should.Throw<ArgumentOutOfRangeException>(() => StreamPosition.Ordinal.From(value));
    }

    [Fact]
    public void From_ShouldStateNoKindAndDefaultShouldBeTheStart()
    {
        // Act
        var typed = StreamPosition.From(42);
        StreamPosition start = StreamPosition.Start;

        // Assert
        (typed.Kind, typed.Value).ShouldBe((StreamPositionKind.Any, 42));
        default(StreamPosition).Equals(start).ShouldBeTrue();
        StreamPosition.From(0).Equals(start).ShouldBeTrue();
    }

    [Fact]
    public void From_WithAKind_ShouldMakeAPositionOfItAndLeaveAnyUnstated()
    {
        // Act
        var ordinal = StreamPosition.From(7, StreamPositionKind.Ordinal);
        var unstated = StreamPosition.From(7, StreamPositionKind.Any);

        // Assert
        ordinal.Equals(StreamPosition.Ordinal.From(7)).ShouldBeTrue();
        unstated.Equals(StreamPosition.From(7)).ShouldBeTrue();
        Should.Throw<ArgumentOutOfRangeException>(() => StreamPosition.From(-1, StreamPositionKind.Revision));
    }

    [Fact]
    public void Numbering_ShouldMakePositionsOfItsKind()
    {
        // Act
        var revision = StreamPosition.Revision.From(7);
        var sequenceStart = StreamPosition.Sequence.Start;
        var ordinalEnd = StreamPosition.Ordinal.End;

        // Assert
        (revision.Kind, revision.Value).ShouldBe((StreamPositionKind.Revision, 7));
        (sequenceStart.Kind, sequenceStart.IsStart, sequenceStart.Value).ShouldBe((StreamPositionKind.Sequence, true, 0));
        (ordinalEnd.Kind, ordinalEnd.IsEnd).ShouldBe((StreamPositionKind.Ordinal, true));
    }

    [Fact]
    public void IsStartAndIsEnd_ShouldHoldForEveryKind()
    {
        // Arrange
        StreamPosition anyStart = StreamPosition.Start;
        StreamPosition anyEnd = StreamPosition.End;

        // Act & Assert
        anyStart.IsStart.ShouldBeTrue();
        StreamPosition.Revision.From(0).IsStart.ShouldBeTrue();
        StreamPosition.Revision.From(1).IsStart.ShouldBeFalse();
        anyEnd.IsEnd.ShouldBeTrue();
        StreamPosition.Sequence.End.IsEnd.ShouldBeTrue();
        anyStart.IsEnd.ShouldBeFalse();
    }

    [Fact]
    public void Value_OnAnEnd_ShouldThrowBecauseItHasNoNumber()
    {
        // Arrange
        StreamPosition end = StreamPosition.End;

        // Act & Assert
        Should.Throw<InvalidOperationException>(() => end.Value).Message.ShouldContain("IsEnd");
        Should.Throw<InvalidOperationException>(() => StreamPosition.Ordinal.End.Value);
    }

    [Fact]
    public void ToKind_ShouldGiveAnUnstatedPositionTheKindAndKeepOneAlreadyOfIt()
    {
        // Arrange
        StreamPosition end = StreamPosition.End;

        // Act
        var taken = StreamPosition.From(42).ToKind(StreamPositionKind.Revision);
        var kept = StreamPosition.Ordinal.From(3).ToKind(StreamPositionKind.Ordinal);
        var takenEnd = end.ToKind(StreamPositionKind.Sequence);

        // Assert
        taken.Equals(StreamPosition.Revision.From(42)).ShouldBeTrue();
        kept.Equals(StreamPosition.Ordinal.From(3)).ShouldBeTrue();
        takenEnd.Equals(StreamPosition.Sequence.End).ShouldBeTrue();
    }

    [Fact]
    public void ToKind_WhenThePositionStatesAnotherKindOrTheKindIsAny_ShouldThrowSayingBoth()
    {
        // Act
        var contradicted = Should.Throw<ArgumentException>(() => StreamPosition.Sequence.From(42).ToKind(StreamPositionKind.Revision));
        var unresolved = Should.Throw<ArgumentException>(() => StreamPosition.From(42).ToKind(StreamPositionKind.Any));

        // Assert
        contradicted.Message.ShouldContain("a sequence position");
        contradicted.Message.ShouldContain("a revision");
        unresolved.ParamName.ShouldBe("kind");
    }

    [Fact]
    public void Equals_ShouldBeStrictOnKindAndNumber()
    {
        // Arrange
        StreamPosition anyEnd = StreamPosition.End;

        // Act & Assert
        StreamPosition.Revision.From(5).Equals(StreamPosition.Revision.From(5)).ShouldBeTrue();
        StreamPosition.Revision.From(5).Equals(StreamPosition.Sequence.From(5)).ShouldBeFalse();
        StreamPosition.From(5).Equals(StreamPosition.Revision.From(5)).ShouldBeFalse();
        StreamPosition.Ordinal.End.Equals(anyEnd).ShouldBeFalse();
        StreamPosition.Revision.From(5).GetHashCode().ShouldBe(StreamPosition.Revision.From(5).GetHashCode());
        StreamPosition.Revision.From(5).Equals((object)StreamPosition.Revision.From(5)).ShouldBeTrue();
    }

    [Fact]
    public void Matches_ShouldLetAnUnstatedKindTakeTheOthers()
    {
        // Arrange
        StreamPosition anyEnd = StreamPosition.End;

        // Act & Assert
        StreamPosition.From(5).Matches(StreamPosition.Revision.From(5)).ShouldBeTrue();
        StreamPosition.Revision.From(5).Matches(StreamPosition.From(5)).ShouldBeTrue();
        StreamPosition.Ordinal.End.Matches(anyEnd).ShouldBeTrue();
        StreamPosition.Revision.From(5).Matches(StreamPosition.Sequence.From(5)).ShouldBeFalse();
        StreamPosition.From(5).Matches(StreamPosition.Revision.From(6)).ShouldBeFalse();
    }

    [Fact]
    public void CompareTo_ShouldOrderPositionsOfOneKindWithTheEndLast()
    {
        // Arrange
        var five = StreamPosition.Sequence.From(5);
        var nine = StreamPosition.Sequence.From(9);

        // Act & Assert
        (five < nine).ShouldBeTrue();
        (nine <= StreamPosition.Sequence.From(9)).ShouldBeTrue();
        (nine > five).ShouldBeTrue();
        (five >= nine).ShouldBeFalse();
        (nine < StreamPosition.Sequence.End).ShouldBeTrue();
        five.CompareTo(StreamPosition.Sequence.From(5)).ShouldBe(0);
    }

    [Fact]
    public void CompareTo_AcrossKinds_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<ArgumentException>(() => StreamPosition.Revision.From(5).CompareTo(StreamPosition.Sequence.From(5)));
        Should.Throw<ArgumentException>(() => StreamPosition.Revision.From(5) < StreamPosition.Ordinal.From(9));
    }

    [Fact]
    public void CompareTo_WithAPositionOfNoStatedKind_ShouldTakeTheOthersKindAndABareNumberIsOne()
    {
        // Arrange
        StreamPosition? checkpoint = StreamPosition.Sequence.From(40);

        // Act & Assert
        (StreamPosition.From(5) < StreamPosition.Ordinal.From(9)).ShouldBeTrue();
        (checkpoint >= 40).ShouldBeTrue();
        (checkpoint > 40).ShouldBeFalse();
        ((StreamPosition)42).Equals(StreamPosition.From(42)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(41, 42)]
    public void Next_ShouldAdvanceByOneAndKeepTheKind(long from, long expected)
    {
        // Arrange
        var sut = StreamPosition.Ordinal.From(from);

        // Act
        var next = sut.Next();

        // Assert
        next.Equals(StreamPosition.Ordinal.From(expected)).ShouldBeTrue();
    }

    [Fact]
    public void Next_OnAnEnd_ShouldThrow()
    {
        // Act & Assert
        Should.Throw<InvalidOperationException>(() => StreamPosition.Revision.End.Next());
    }

    [Fact]
    public void ToString_ShouldBeInvariantDigitsWithTheKindWhereOneIsStated()
    {
        // Arrange
        StreamPosition anyEnd = StreamPosition.End;

        // Act & Assert
        StreamPosition.From(1234567).ToString().ShouldBe("1234567");
        StreamPosition.Revision.From(42).ToString().ShouldBe("Revision 42");
        StreamPosition.Ordinal.End.ToString().ShouldBe("Ordinal End");
        anyEnd.ToString().ShouldBe("End");
    }
}
