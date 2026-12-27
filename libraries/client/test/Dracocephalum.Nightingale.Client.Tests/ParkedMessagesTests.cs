using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using FakeItEasy;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Client.Tests;

/// <summary>
/// Listing, skipping and replaying a persistent subscription's parked messages over scripted unary calls: what the
/// client asks and what it makes of the answer.
/// </summary>
public sealed class ParkedMessagesTests
{
    private static readonly DateTimeOffset At = new(2026, 9, 21, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid EventId = Guid.Parse("0198f3a2-0000-7000-8000-000000000042");

    [Fact]
    public async Task ListParked_ShouldAskForAPageAndReturnItsMessages()
    {
        // Arrange
        var asked = new List<ListMessagesRequest>();
        var invoker = Answering(asked, new ListParkedResponse
        {
            Messages = { new ParkedMessage { Position = 8, EventId = EventId.ToString("D"), Reason = "poison", RetryCount = 2, ParkedAt = Timestamp.FromDateTimeOffset(At), Sequence = 900, Revision = 3 } },
        });
        await using var sut = new NightingaleClient(invoker);

        // Act
        var page = await sut.GetStream("$ce-orders").GetPersistentSubscription("billing").ListParkedAsync(after: 7, limit: 25, TestContext.Current.CancellationToken);
        await sut.GetStream("$ce-orders").GetPersistentSubscription("billing").ListParkedAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        page.ShouldHaveSingleItem().ShouldBe(new ParkedMessageInfo(8, EventId, "poison", 2, At, 900, 3));
        asked[0].ShouldBe(new ListMessagesRequest { Stream = "$ce-orders", Name = "billing", After = 7, Limit = 25 });
        asked[1].HasAfter.ShouldBeFalse();
        asked[1].Limit.ShouldBe(100);
    }

    [Fact]
    public async Task ListOutbox_ShouldReturnItsMessagesWithWhenTheyAreDue()
    {
        // Arrange
        var invoker = Answering(new List<ListMessagesRequest>(), new ListOutboxResponse
        {
            Messages = { new OutboxMessage { Position = 3, EventId = EventId.ToString("D"), Reason = "poison", RetryCount = 2, DueAt = Timestamp.FromDateTimeOffset(At), Sequence = 900, Revision = 3 } },
        });
        await using var sut = new NightingaleClient(invoker);

        // Act
        var page = await sut.GetStream("orders-1").GetPersistentSubscription("billing").ListOutboxAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        page.ShouldHaveSingleItem().ShouldBe(new OutboxMessageInfo(3, EventId, "poison", 2, At, 900, 3));
    }

    [Fact]
    public async Task Skip_ShouldAskForAllOneOrThoseBelowANumberAndReturnHowManyWent()
    {
        // Arrange
        var asked = new List<ParkedMessagesRequest>();
        var invoker = Answering(asked, new SkipParkedResponse { Skipped = 2 });
        await using var sut = new NightingaleClient(invoker);

        // Act
        var all = await sut.GetStream("orders-1").GetPersistentSubscription("billing").SkipParkedAsync(cancellationToken: TestContext.Current.CancellationToken);
        await sut.GetStream("orders-1").GetPersistentSubscription("billing").SkipParkedAsync(position: 7, TestContext.Current.CancellationToken);
        await sut.GetStream("orders-1").GetPersistentSubscription("billing").SkipParkedBeforeAsync(4, TestContext.Current.CancellationToken);

        // Assert
        all.ShouldBe(2);
        asked.Select(request => request.WhichCase).ShouldBe([ParkedMessagesRequest.WhichOneofCase.All, ParkedMessagesRequest.WhichOneofCase.Position, ParkedMessagesRequest.WhichOneofCase.Before]);
        asked[1].Position.ShouldBe(7);
        asked[2].Before.ShouldBe(4);
    }

    [Fact]
    public async Task Skip_WhenTheOneIsNotParked_ShouldFailAsNotFound()
    {
        // Arrange
        var info = new Google.Rpc.ErrorInfo { Domain = "nightingale", Reason = "PARKED_MESSAGE_NOT_FOUND", Metadata = { ["stream"] = "orders-1", ["persistent_subscription"] = "billing", ["position"] = "9" } };
        var failure = new Google.Rpc.Status { Code = (int)StatusCode.NotFound, Message = "PARKED_MESSAGE_NOT_FOUND", Details = { Any.Pack(info) } }.ToRpcException();
        var invoker = A.Fake<CallInvoker>();
        A.CallTo(() => invoker.AsyncUnaryCall(A<Method<ParkedMessagesRequest, SkipParkedResponse>>._, A<string?>._, A<CallOptions>._, A<ParkedMessagesRequest>._))
            .ReturnsLazily(_ => Unary(Task.FromException<SkipParkedResponse>(failure)));
        await using var sut = new NightingaleClient(invoker);

        // Act & Assert
        await Should.ThrowAsync<ParkedMessageNotFoundException>(() => sut.GetStream("orders-1").GetPersistentSubscription("billing").SkipParkedAsync(position: 9, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReplayBefore_ShouldAskForThoseBelowTheNumber()
    {
        // Arrange
        var asked = new List<ParkedMessagesRequest>();
        var invoker = Answering(asked, new ReplayParkedResponse { Replayed = 3 });
        await using var sut = new NightingaleClient(invoker);

        // Act
        var replayed = await sut.GetStream("orders-1").GetPersistentSubscription("billing").ReplayParkedBeforeAsync(5, TestContext.Current.CancellationToken);

        // Assert
        replayed.ShouldBe(3);
        asked.ShouldHaveSingleItem().ShouldBe(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Before = 5 });
    }

    [Fact]
    public async Task Replay_ShouldAskForAllOrTheOneAndReturnHowManyWentBack()
    {
        // Arrange
        var asked = new List<ParkedMessagesRequest>();
        var invoker = Answering(asked, new ReplayParkedResponse { Replayed = 2 });
        await using var sut = new NightingaleClient(invoker);

        // Act
        var all = await sut.GetStream("orders-1").GetPersistentSubscription("billing").ReplayParkedAsync(cancellationToken: TestContext.Current.CancellationToken);
        await sut.GetStream("orders-1").GetPersistentSubscription("billing").ReplayParkedAsync(position: 7, TestContext.Current.CancellationToken);

        // Assert
        all.ShouldBe(2);
        asked.Select(request => request.WhichCase).ShouldBe([ParkedMessagesRequest.WhichOneofCase.All, ParkedMessagesRequest.WhichOneofCase.Position]);
        (asked[1].Stream, asked[1].Name, asked[1].Position).ShouldBe(("orders-1", "billing", 7L));
    }

    private static CallInvoker Answering<TRequest, TResponse>(List<TRequest> asked, TResponse response)
        where TRequest : class
        where TResponse : class
    {
        var invoker = A.Fake<CallInvoker>();
        A.CallTo(() => invoker.AsyncUnaryCall(A<Method<TRequest, TResponse>>._, A<string?>._, A<CallOptions>._, A<TRequest>._))
            .ReturnsLazily(call =>
            {
                asked.Add(call.GetArgument<TRequest>(3)!);
                return Unary(Task.FromResult(response));
            });
        return invoker;
    }

    private static AsyncUnaryCall<TResponse> Unary<TResponse>(Task<TResponse> response) =>
        new(response, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
}
