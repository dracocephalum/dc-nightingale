using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using FakeItEasy;
using Google.Rpc;
using Grpc.Core;
using Shouldly;

using WireKind = Dracocephalum.Nightingale.Protocols.Grpc.V1.StreamPositionKind;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>What a stream is said to support, by its shape, the store's ordinals and the host's deletion level; the caller's role is in the authorization tests.</summary>
public sealed partial class StreamsServiceTests
{
    [Theory]
    [InlineData("orders-1", DeletionLevel.None, true, false, false)]
    [InlineData("orders-1", DeletionLevel.Archive, true, true, false)]
    [InlineData("orders-1", DeletionLevel.Delete, true, true, true)]
    [InlineData("$$orders-1", DeletionLevel.Delete, false, false, false)]
    public async Task GetStreamCapabilities_OfAStreamReadByRevision_ShouldSayWhatTheDeletionLevelAllows(string stream, DeletionLevel level, bool canAppend, bool canArchive, bool canDelete)
    {
        // Arrange
        _serverOptions.Deletion.Allowed = level;
        A.CallTo(() => _store.OrdinalsEnabled).Returns(true);
        var client = new Streams.StreamsClient(_channel);

        // Act
        var response = await client.GetStreamCapabilitiesAsync(new GetStreamCapabilitiesRequest { Stream = stream }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.DefaultPositionKind.ShouldBe(WireKind.Revision);
        response.SupportedPositionKinds.ShouldBe([WireKind.Revision]);
        (response.CanAppend, response.CanArchive, response.CanDelete).ShouldBe((canAppend, canArchive, canDelete));
    }

    [Theory]
    [InlineData("$all", true, false)]
    [InlineData("$ce-orders", true, true)]
    [InlineData("$ce-orders", false, false)]
    [InlineData("$et-order_placed", true, true)]
    [InlineData("$de", true, false)]
    public async Task GetStreamCapabilities_OfAStreamReadBySequence_ShouldAddOrdinalsWhereTheStreamAndTheStoreHaveThemAndAllowNoWrite(string stream, bool ordinalsEnabled, bool byOrdinal)
    {
        // Arrange: the deletion level is at its highest, so what is refused is the stream's shape.
        _serverOptions.Deletion.Allowed = DeletionLevel.Delete;
        A.CallTo(() => _store.OrdinalsEnabled).Returns(ordinalsEnabled);
        var client = new Streams.StreamsClient(_channel);

        // Act
        var response = await client.GetStreamCapabilitiesAsync(new GetStreamCapabilitiesRequest { Stream = stream }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.DefaultPositionKind.ShouldBe(WireKind.Sequence);
        response.SupportedPositionKinds.ShouldBe(byOrdinal ? [WireKind.Sequence, WireKind.Ordinal] : [WireKind.Sequence]);
        (response.CanAppend, response.CanArchive, response.CanDelete).ShouldBe((false, false, false));
    }

    [Fact]
    public async Task GetStreamCapabilities_OfANameThatIsNoStreams_ShouldRefuseTheName()
    {
        // Arrange
        var client = new Streams.StreamsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.GetStreamCapabilitiesAsync(new GetStreamCapabilitiesRequest { Stream = "$nope" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull().Reason.ShouldBe("INVALID_STREAM_NAME");
    }
}
