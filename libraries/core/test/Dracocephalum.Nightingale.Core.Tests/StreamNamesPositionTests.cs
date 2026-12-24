using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

/// <summary>What kind of position a stream is read in, given the kind a caller stated, and a position as its stream reads it.</summary>
public sealed class StreamNamesPositionTests
{
    [Theory]
    [InlineData("orders-1", StreamPositionKind.Any, StreamPositionKind.Revision)]
    [InlineData("orders-1", StreamPositionKind.Revision, StreamPositionKind.Revision)]
    [InlineData("$all", StreamPositionKind.Any, StreamPositionKind.Sequence)]
    [InlineData("$all", StreamPositionKind.Sequence, StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Any, StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Sequence, StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Ordinal, StreamPositionKind.Ordinal)]
    public void ResolvePositionKind_ShouldBeTheStreamsOwnOrOrdinalsWhereAVirtualStreamIsAskedForThem(string stream, StreamPositionKind stated, StreamPositionKind expected)
    {
        // Act & Assert
        StreamNames.ResolvePositionKind(stream, stated).ShouldBe(expected);
    }

    [Theory]
    [InlineData("orders-1", StreamPositionKind.Sequence)]
    [InlineData("orders-1", StreamPositionKind.Ordinal)]
    [InlineData("$all", StreamPositionKind.Revision)]
    [InlineData("$all", StreamPositionKind.Ordinal)]
    [InlineData("$ce-orders", StreamPositionKind.Revision)]
    public void ResolvePositionKind_WhenTheStreamIsNotReadInTheKindStated_ShouldThrowNamingTheStream(string stream, StreamPositionKind stated)
    {
        // Act
        var refused = Should.Throw<ArgumentException>(() => StreamNames.ResolvePositionKind(stream, stated));

        // Assert
        refused.Message.ShouldContain(stream);
    }

    [Fact]
    public void ResolvePosition_ShouldGiveAnUnstatedPositionTheStreamsKindAndKeepAStatedOne()
    {
        // Arrange
        StreamPosition end = StreamPosition.End;

        // Act & Assert
        StreamNames.ResolvePosition("orders-1", StreamPosition.From(42)).ShouldBe(StreamPosition.Revision.From(42));
        StreamNames.ResolvePosition("$all", end).ShouldBe(StreamPosition.Sequence.End);
        StreamNames.ResolvePosition("$ce-orders", StreamPosition.Ordinal.End).ShouldBe(StreamPosition.Ordinal.End);
        Should.Throw<ArgumentException>(() => StreamNames.ResolvePosition("orders-1", StreamPosition.Sequence.From(42)));
    }
}
