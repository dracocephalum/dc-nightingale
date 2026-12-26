using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

public sealed class StreamMetadataResultTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(0L, true)]
    [InlineData(3L, true)]
    public void Exists_ShouldTellWhetherMetadataWasEverSet(long? revision, bool expected)
    {
        // Arrange
        var sut = new StreamMetadataResult("orders-1", revision is { } set ? StreamState.StreamRevision(set) : StreamState.NoStream, StreamMetadata.Empty);

        // Act
        var exists = sut.Exists;

        // Assert
        exists.ShouldBe(expected);
    }
}
