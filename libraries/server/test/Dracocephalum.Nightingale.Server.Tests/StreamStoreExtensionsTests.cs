using System.Text;
using System.Text.Json.Nodes;
using FakeItEasy;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>
/// The reads of <c>$all</c> and of a virtual stream asked by the stream and the kind of position:
/// which of the store's own reads each goes to, and that a plain stream is refused.
/// </summary>
public sealed class StreamStoreExtensionsTests
{
    private static readonly StreamDescriptor All = StreamDescriptor.Parse("$all");
    private static readonly StreamDescriptor Category = StreamDescriptor.Parse("$ce-orders");
    private static readonly StreamDescriptor Plain = StreamDescriptor.Parse("orders-1");

    [Fact]
    public async Task GetRangeAsync_WhenTheStreamIsAllAndTheStoreHasEvents_ShouldBeZeroToTheHead()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());

        // Act
        var range = await sut.GetRangeAsync(All, StreamPositionKind.Sequence, 42, TestContext.Current.CancellationToken);

        // Assert
        range.ShouldBe(StreamRange.From(StreamPositionKind.Sequence, 0, 42));
    }

    [Fact]
    public async Task GetRangeAsync_WhenTheStreamIsAllAndTheStoreIsEmpty_ShouldBeNull()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());

        // Act
        var range = await sut.GetRangeAsync(All, StreamPositionKind.Sequence, 0, TestContext.Current.CancellationToken);

        // Assert
        range.ShouldBeNull();
    }

    [Fact]
    public async Task GetRangeAsync_WhenAVirtualStreamIsReadBySequence_ShouldAskTheStoreForItsRangeUpToTheHead()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());
        var expected = StreamRange.From(StreamPositionKind.Sequence, 3, 40);
        A.CallTo(() => sut.GetVirtualStreamRangeAsync(Category.Virtual, 42, A<CancellationToken>._)).Returns(expected);

        // Act
        var range = await sut.GetRangeAsync(Category, StreamPositionKind.Sequence, 42, TestContext.Current.CancellationToken);

        // Assert
        range.ShouldBe(expected);
    }

    [Fact]
    public async Task GetRangeAsync_WhenAVirtualStreamIsReadByOrdinal_ShouldAskTheStoreForItsOrdinals()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());
        var expected = StreamRange.From(StreamPositionKind.Ordinal, 0, 7);
        A.CallTo(() => sut.GetOrdinalRangeAsync(Category.Virtual, A<CancellationToken>._)).Returns(expected);

        // Act
        var range = await sut.GetRangeAsync(Category, StreamPositionKind.Ordinal, 42, TestContext.Current.CancellationToken);

        // Assert
        range.ShouldBe(expected);
    }

    [Fact]
    public async Task GetRangeAsync_WhenTheStreamIsPlain_ShouldThrow()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());

        // Act
        var act = () => sut.GetRangeAsync(Plain, StreamPositionKind.Sequence, 42, TestContext.Current.CancellationToken);

        // Assert
        (await act.ShouldThrowAsync<ArgumentException>()).Message.ShouldContain("orders-1");
    }

    [Fact]
    public async Task ReadPageAsync_WhenTheStreamIsAll_ShouldReadAllUpToTheHead()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());
        IReadOnlyList<EventRecord> expected = [Record(sequence: 5)];
        A.CallTo(() => sut.ReadAllAsync(Direction.Forwards, 5, 42, 10, A<CancellationToken>._)).Returns(expected);

        // Act
        var page = await sut.ReadPageAsync(All, StreamPositionKind.Sequence, Direction.Forwards, 5, 42, 10, TestContext.Current.CancellationToken);

        // Assert
        page.ShouldBeSameAs(expected);
    }

    [Fact]
    public async Task ReadPageAsync_WhenAVirtualStreamIsReadBySequence_ShouldReadTheVirtualStreamUpToTheHead()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());
        IReadOnlyList<EventRecord> expected = [Record(sequence: 5)];
        A.CallTo(() => sut.ReadVirtualAsync(Category.Virtual, Direction.Backwards, 5, 42, 10, A<CancellationToken>._)).Returns(expected);

        // Act
        var page = await sut.ReadPageAsync(Category, StreamPositionKind.Sequence, Direction.Backwards, 5, 42, 10, TestContext.Current.CancellationToken);

        // Assert
        page.ShouldBeSameAs(expected);
    }

    [Fact]
    public async Task ReadPageAsync_WhenAVirtualStreamIsReadByOrdinal_ShouldReadByOrdinal()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());
        IReadOnlyList<EventRecord> expected = [Record(sequence: 5) with { Ordinal = 2 }];
        A.CallTo(() => sut.ReadByOrdinalAsync(Category.Virtual, Direction.Forwards, 2, 10, A<CancellationToken>._)).Returns(expected);

        // Act
        var page = await sut.ReadPageAsync(Category, StreamPositionKind.Ordinal, Direction.Forwards, 2, 42, 10, TestContext.Current.CancellationToken);

        // Assert
        page.ShouldBeSameAs(expected);
    }

    [Fact]
    public void ReadPageAsync_WhenTheStreamIsPlain_ShouldThrow()
    {
        // Arrange
        var sut = A.Fake<IStreamStore>(options => options.Strict());

        // Act
        Action act = () => _ = sut.ReadPageAsync(Plain, StreamPositionKind.Sequence, Direction.Forwards, 0, 42, 10, TestContext.Current.CancellationToken);

        // Assert
        Should.Throw<ArgumentException>(act).Message.ShouldContain("orders-1");
    }

    [Theory]
    [InlineData(StreamPositionKind.Revision, 3)]
    [InlineData(StreamPositionKind.Sequence, 20)]
    [InlineData(StreamPositionKind.Ordinal, 8)]
    public void GetPosition_WhenAskedForAKind_ShouldBeTheEventsNumberOfThatKind(StreamPositionKind kind, long expected)
    {
        // Arrange
        var sut = Record(sequence: 20) with { Ordinal = 8 };

        // Act
        var position = sut.GetPosition(kind);

        // Assert
        position.ShouldBe(StreamPosition.From(expected, kind));
    }

    [Fact]
    public void GetPosition_WhenAskedForAnOrdinalTheEventHasNot_ShouldThrow()
    {
        // Arrange
        var sut = Record(sequence: 20);

        // Act
        Action act = () => _ = sut.GetPosition(StreamPositionKind.Ordinal);

        // Assert
        Should.Throw<InvalidOperationException>(act);
    }

    private static EventRecord Record(long sequence) =>
        new(Guid.NewGuid(), "orders-1", 3, sequence, "order_placed", DateTimeOffset.UnixEpoch, Encoding.UTF8.GetBytes("{}"), new JsonObject());
}
