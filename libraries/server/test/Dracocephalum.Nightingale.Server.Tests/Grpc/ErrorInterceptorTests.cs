using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Grpc;
using FakeItEasy;
using Google.Rpc;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Grpc;

/// <summary>What a call that throws ends with, for each of the four shapes a call has.</summary>
public sealed class ErrorInterceptorTests
{
    private readonly ServerCallContext _context = A.Fake<ServerCallContext>();
    private readonly ErrorInterceptor _sut = new();

    public static TheoryData<Exception> LeftAsThrown => new()
    {
        new RpcException(new global::Grpc.Core.Status(StatusCode.Aborted, "A status a service built itself.")),
        new InvalidOperationException("Nobody's refusal."),
        new ArgumentNullException("store"),
    };

    [Fact]
    public async Task UnaryServerHandler_WhenTheCallIsRefused_ShouldEndWithTheStatusTheTablePromises()
    {
        // Act
        var exception = await Should.ThrowAsync<RpcException>(() => _sut.UnaryServerHandler<PingRequest, PingResponse>(new PingRequest(), _context, (_, _) => throw new PersistentSubscriptionNotFoundException("orders-1", "billing")));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.NotFound);
        exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull().Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task UnaryServerHandler_WhenTheCallSucceeds_ShouldGiveItsAnswer()
    {
        // Arrange
        var answer = new PingResponse { Version = "1" };

        // Act
        var response = await _sut.UnaryServerHandler<PingRequest, PingResponse>(new PingRequest(), _context, (_, _) => Task.FromResult(answer));

        // Assert
        response.ShouldBeSameAs(answer);
    }

    [Theory]
    [MemberData(nameof(LeftAsThrown))]
    public async Task UnaryServerHandler_WhenWhatIsThrownIsNoRefusalTheTableKnows_ShouldLeaveItAsItWasThrown(Exception thrown)
    {
        // Act
        var exception = await Should.ThrowAsync<Exception>(() => _sut.UnaryServerHandler<PingRequest, PingResponse>(new PingRequest(), _context, (_, _) => throw thrown));

        // Assert
        exception.ShouldBeSameAs(thrown);
    }

    [Fact]
    public async Task UnaryServerHandler_WhenTheCallIsCancelled_ShouldLeaveTheCancellationAsItWasThrown()
    {
        // Arrange
        var thrown = new OperationCanceledException();
        Exception? caught = null;

        // Act
        try
        {
            await _sut.UnaryServerHandler<PingRequest, PingResponse>(new PingRequest(), _context, (_, _) => throw thrown);
        }
        catch (OperationCanceledException exception)
        {
            caught = exception;
        }

        // Assert
        caught.ShouldBeSameAs(thrown);
    }

    [Fact]
    public async Task ServerStreamingServerHandler_WhenTheCallIsRefusedPartWay_ShouldEndWithTheStatus()
    {
        // Arrange
        var written = A.Fake<IServerStreamWriter<ReadResponse>>();

        // Act: a message is written, and then the stream is found to be one that is not read so.
        var exception = await Should.ThrowAsync<RpcException>(() => _sut.ServerStreamingServerHandler<ReadRequest, ReadResponse>(new ReadRequest(), written, _context, async (_, stream, _) =>
        {
            await stream.WriteAsync(new ReadResponse());
            throw new OrdinalsNotEnabledException("$ce-orders");
        }));

        // Assert
        exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull().Reason.ShouldBe("ORDINALS_NOT_ENABLED");
        A.CallTo(() => written.WriteAsync(A<ReadResponse>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ClientStreamingServerHandler_WhenTheCallIsRefused_ShouldEndWithTheStatus()
    {
        // Act
        var exception = await Should.ThrowAsync<RpcException>(() => _sut.ClientStreamingServerHandler<AppendRequest, AppendResponse>(A.Fake<IAsyncStreamReader<AppendRequest>>(), _context, (_, _) => throw new ArgumentException("An append names its stream first.")));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        exception.Status.Detail.ShouldBe("An append names its stream first.");
    }

    [Fact]
    public async Task DuplexStreamingServerHandler_WhenTheCallIsRefused_ShouldEndWithTheStatus()
    {
        // Act
        var exception = await Should.ThrowAsync<RpcException>(() => _sut.DuplexStreamingServerHandler<PersistentReadRequest, PersistentReadResponse>(
            A.Fake<IAsyncStreamReader<PersistentReadRequest>>(),
            A.Fake<IServerStreamWriter<PersistentReadResponse>>(),
            _context,
            (_, _, _) => throw new ConsumerLimitReachedException("orders-1", "billing", 1)));

        // Assert
        exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull().Reason.ShouldBe("CONSUMER_LIMIT_REACHED");
    }
}
