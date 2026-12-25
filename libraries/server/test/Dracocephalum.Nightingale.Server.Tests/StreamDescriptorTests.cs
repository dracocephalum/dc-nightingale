using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

public sealed class StreamDescriptorTests
{
    [Theory]
    [InlineData("orders-1", nameof(StreamShape.Plain), StreamPositionKind.Revision)]
    [InlineData("$$orders-1", nameof(StreamShape.Metadata), StreamPositionKind.Revision)]
    [InlineData("$all", nameof(StreamShape.All), StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$et-OrderPlaced", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$bc-checkout-1", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$category-orders", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$streams", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$de", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    [InlineData("$mde", nameof(StreamShape.Virtual), StreamPositionKind.Sequence)]
    public void Parse_WithAStreamsName_ShouldGiveItsShapeAndTheKindItIsReadIn(string name, string shape, StreamPositionKind kind)
    {
        // Act
        var stream = StreamDescriptor.Parse(name);

        // Assert
        stream.Name.ShouldBe(name);
        stream.Shape.ShouldBe(Enum.Parse<StreamShape>(shape));
        stream.PositionKind.ShouldBe(kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("$unknown")]
    [InlineData("$ce-")]
    [InlineData("$$")]
    [InlineData("$$$all")]
    public void Parse_WithANameThatIsNoStreams_ShouldRefuseTheName(string? name)
    {
        // Act
        var refusal = Should.Throw<InvalidStreamNameException>(() => StreamDescriptor.Parse(name));

        // Assert
        refusal.Stream.ShouldBe(name ?? string.Empty);
    }

    [Fact]
    public void Parse_WithANameLongerThanTheStoreHolds_ShouldRefuseTheName()
    {
        // Arrange
        var fits = new string('a', StreamDescriptor.MaxNameLength);

        // Act
        var stream = StreamDescriptor.Parse(fits);
        var refusal = Should.Throw<InvalidStreamNameException>(() => StreamDescriptor.Parse(fits + "a"));

        // Assert
        stream.Shape.ShouldBe(StreamShape.Plain);
        refusal.Why.ShouldContain("longer");
    }

    [Theory]
    [InlineData("orders-1", nameof(StreamOperation.Append), true)]
    [InlineData("orders-1", nameof(StreamOperation.Reset), true)]
    [InlineData("orders-1", nameof(StreamOperation.Archive), true)]
    [InlineData("orders-1", nameof(StreamOperation.Delete), true)]
    [InlineData("orders-1", nameof(StreamOperation.Metadata), true)]
    [InlineData("orders-1", nameof(StreamOperation.PersistentSubscription), true)]
    [InlineData("orders-1", nameof(StreamOperation.Filter), false)]
    [InlineData("orders-1", nameof(StreamOperation.ReadByOrdinal), false)]
    [InlineData("$$orders-1", nameof(StreamOperation.Append), false)]
    [InlineData("$$orders-1", nameof(StreamOperation.Metadata), false)]
    [InlineData("$$orders-1", nameof(StreamOperation.PersistentSubscription), false)]
    [InlineData("$all", nameof(StreamOperation.Filter), true)]
    [InlineData("$all", nameof(StreamOperation.PersistentSubscription), true)]
    [InlineData("$all", nameof(StreamOperation.Append), false)]
    [InlineData("$all", nameof(StreamOperation.Delete), false)]
    [InlineData("$all", nameof(StreamOperation.ReadByOrdinal), false)]
    [InlineData("$ce-orders", nameof(StreamOperation.ReadByOrdinal), true)]
    [InlineData("$ce-orders", nameof(StreamOperation.PersistentSubscription), true)]
    [InlineData("$ce-orders", nameof(StreamOperation.Filter), false)]
    [InlineData("$ce-orders", nameof(StreamOperation.Append), false)]
    [InlineData("$ce-orders", nameof(StreamOperation.Metadata), false)]
    [InlineData("$bc-checkout-1", nameof(StreamOperation.ReadByOrdinal), true)]
    [InlineData("$category-orders", nameof(StreamOperation.ReadByOrdinal), true)]
    [InlineData("$streams", nameof(StreamOperation.ReadByOrdinal), true)]
    [InlineData("$mde", nameof(StreamOperation.ReadByOrdinal), true)]
    [InlineData("$de", nameof(StreamOperation.ReadByOrdinal), false)]
    [InlineData("$de", nameof(StreamOperation.PersistentSubscription), true)]
    public void Supports_ForAnOperation_ShouldSayWhetherAStreamOfThatShapeTakesIt(string name, string operation, bool expected)
    {
        // Arrange
        var stream = StreamDescriptor.Parse(name);

        // Act
        var supported = stream.Supports(Enum.Parse<StreamOperation>(operation));

        // Assert
        supported.ShouldBe(expected);
    }

    [Fact]
    public void Require_ForAnOperationTheStreamDoesNotTake_ShouldRefuseNamingTheStreamAndTheOperation()
    {
        // Arrange
        var stream = StreamDescriptor.Parse("$ce-orders");

        // Act
        var refusal = Should.Throw<StreamOperationNotSupportedException>(() => stream.Require(StreamOperation.Append));

        // Assert
        refusal.Stream.ShouldBe("$ce-orders");
        refusal.Operation.ShouldBe(StreamOperation.Append);
        refusal.Message.ShouldContain("$ce-orders");
    }

    [Fact]
    public void Require_ForAnOperationTheStreamTakes_ShouldGiveTheStream()
    {
        // Arrange
        var stream = StreamDescriptor.Parse("orders-1");

        // Act
        var required = stream.Require(StreamOperation.Append);

        // Assert
        required.ShouldBeSameAs(stream);
    }

    [Fact]
    public void Require_ForTheMetadataOfANameThatLeavesNoRoomForItsPrefix_ShouldRefuseTheName()
    {
        // Arrange: a name that fits the column, whose metadata stream's would not.
        var stream = StreamDescriptor.Parse(new string('a', StreamDescriptor.MaxNameLength - 1));

        // Act
        var refusal = Should.Throw<InvalidStreamNameException>(() => stream.Require(StreamOperation.Metadata));

        // Assert
        refusal.Why.ShouldContain("metadata stream");
    }

    [Theory]
    [InlineData("orders-1", StreamPositionKind.Any, StreamPositionKind.Revision)]
    [InlineData("orders-1", StreamPositionKind.Revision, StreamPositionKind.Revision)]
    [InlineData("$all", StreamPositionKind.Any, StreamPositionKind.Sequence)]
    [InlineData("$all", StreamPositionKind.Sequence, StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Any, StreamPositionKind.Sequence)]
    [InlineData("$ce-orders", StreamPositionKind.Ordinal, StreamPositionKind.Ordinal)]
    public void ResolvePositionKind_WithAKindTheStreamIsReadIn_ShouldGiveTheKindOfTheCall(string name, StreamPositionKind stated, StreamPositionKind expected)
    {
        // Arrange
        var stream = StreamDescriptor.Parse(name);

        // Act
        var kind = stream.ResolvePositionKind(stated);

        // Assert
        kind.ShouldBe(expected);
    }

    [Theory]
    [InlineData("orders-1")]
    [InlineData("$all")]
    [InlineData("$de")]
    public void ResolvePositionKind_WithOrdinalsOfAStreamThatHasNone_ShouldRefuseAsNotSupported(string name)
    {
        // Arrange
        var stream = StreamDescriptor.Parse(name);

        // Act
        var refusal = Should.Throw<StreamOperationNotSupportedException>(() => stream.ResolvePositionKind(StreamPositionKind.Ordinal));

        // Assert
        refusal.Operation.ShouldBe(StreamOperation.ReadByOrdinal);
    }

    [Theory]
    [InlineData("orders-1", StreamPositionKind.Sequence)]
    [InlineData("$all", StreamPositionKind.Revision)]
    [InlineData("$ce-orders", StreamPositionKind.Revision)]
    public void ResolvePositionKind_WithAnotherKindThanTheStreamIsReadIn_ShouldRefuseTheArgument(string name, StreamPositionKind stated)
    {
        // Arrange
        var stream = StreamDescriptor.Parse(name);

        // Act
        var refusal = Should.Throw<ArgumentException>(() => stream.ResolvePositionKind(stated));

        // Assert
        refusal.ShouldNotBeOfType<InvalidStreamNameException>();
        refusal.Message.ShouldContain(name);
    }
}
