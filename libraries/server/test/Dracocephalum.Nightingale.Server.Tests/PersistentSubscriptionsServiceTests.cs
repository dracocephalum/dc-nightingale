using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Dracocephalum.Nightingale.Server.Grpc;
using Dracocephalum.Nightingale.Server.Subscriptions;
using FakeItEasy;
using FakeItEasy.Configuration;
using Google.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests;

/// <summary>
/// The service over fakes of both stores: the unary calls and their errors, and one consumer's
/// conversation from options to acknowledgement.
/// </summary>
public sealed partial class PersistentSubscriptionsServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Created = new(2026, 9, 21, 8, 0, 0, TimeSpan.Zero);

    // How long a call the server makes on a task of its own is waited for: nothing else ends that wait.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly IStreamStore _store = A.Fake<IStreamStore>(options => options.Strict());
    private readonly IPersistentSubscriptionRepository _subscriptions = A.Fake<IPersistentSubscriptionRepository>();
    private readonly FakeTail _tail = new();
    private WebApplication? _app;
    private GrpcChannel? _channel;

    public async ValueTask InitializeAsync()
    {
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>._, A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).Returns((LeaseHolder?)null);
        A.CallTo(() => _subscriptions.LeaseHolderAsync(A<string>._, A<CancellationToken>._)).Returns((LeaseHolder?)null);
        A.CallTo(() => _subscriptions.DueAsync(A<Guid>._, A<DateTimeOffset>._, A<CancellationToken>._)).Returns(new List<SubscriptionOutboxMessage>());

        // The lease is this instance's unless a test says otherwise: every fenced write lands.
        A.CallTo(() => _subscriptions.SaveCheckpointAsync(A<Guid>._, A<StreamPosition>._, A<string>._, A<CancellationToken>._)).Returns(true);
        A.CallTo(() => _subscriptions.ParkAsync(A<SubscriptionParkedMessage>._, A<string>._, A<CancellationToken>._)).Returns(true);
        A.CallTo(() => _subscriptions.DequeueAsync(A<Guid>._, A<long>._, A<string>._, A<CancellationToken>._)).Returns(true);
        A.CallTo(() => _subscriptions.SaveLiveAsync(A<Guid>._, A<PersistentSubscriptionLive?>._, A<string>._, A<CancellationToken>._)).Returns(true);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddNightingaleServer();
        builder.Services.AddNightingaleOptions(new TestOptions { Auth = { Enabled = false } });
        builder.Services.AddSingleton(_store);
        builder.Services.AddSingleton(_subscriptions);
        builder.Services.AddSingleton<IStoreTail>(_tail);
        _app = builder.Build();
        _app.MapNightingaleServer();
        await _app.StartAsync();
        _channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = _app.GetTestServer().CreateHandler() });
    }

    public async ValueTask DisposeAsync()
    {
        _channel?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Create_ShouldStoreThePersistentSubscriptionWithItsSettingsAndNoCheckpoint()
    {
        // Arrange
        PersistentSubscriptionDefinition? captured = null;
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Invokes(call => captured = call.GetArgument<PersistentSubscriptionDefinition>(0));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromStart = new(), MaxRetryCount = 3 } }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var definition = captured.ShouldNotBeNull();
        definition.Stream.ShouldBe("orders-1");
        definition.Name.ShouldBe("billing");
        definition.Checkpoint.ShouldBeNull();
        definition.Settings.Start.ShouldBe(StreamPosition.Revision.Start);
        definition.Settings.MaxRetryCount.ShouldBe(3);
        definition.Settings.MessageTimeout.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Create_ShouldAnswerThatItCreatedThePersistentSubscription()
    {
        // Arrange
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var response = await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.Created.ShouldBeTrue();
    }

    [Fact]
    public async Task Create_IfNotExistsWhenOneIsThereUnderTheSameSettings_ShouldAnswerThatItWasThere()
    {
        // Arrange: no settings sent are the defaults, which start at the end.
        StreamPosition end = StreamPosition.End;
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Throws(new PersistentSubscriptionExistsException("orders-1", "billing"));
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default with { Start = end.ToKind(StreamPositionKind.Revision) }));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var response = await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", IfNotExists = true }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.Created.ShouldBeFalse();
    }

    [Fact]
    public async Task Create_IfNotExistsWhenOneIsThereUnderOtherSettings_ShouldRefuseAsExistingWithTheSettingsThatDiffer()
    {
        // Arrange
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Throws(new PersistentSubscriptionExistsException("orders-1", "billing"));
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default with { Start = StreamPosition.Revision.Start, BufferSize = 20 }));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", IfNotExists = true }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.AlreadyExists);
        var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_EXISTS");
        info.Metadata["differing_settings"].ShouldBe("Start,BufferSize");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Delete_ShouldAnswerWhetherItDeletedThePersistentSubscription(bool ifExists, bool existed)
    {
        // Arrange
        A.CallTo(() => _subscriptions.DeleteAsync("orders-1", "billing", A<CancellationToken>._)).Returns(existed);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var response = await client.DeleteAsync(new DeletePersistentSubscriptionRequest { Stream = "orders-1", Name = "billing", IfExists = ifExists }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.Deleted.ShouldBe(existed);
    }

    [Fact]
    public async Task Create_UnderOrdinalNumbering_ShouldStoreTheNumberingWithThePersistentSubscription()
    {
        // Arrange
        PersistentSubscriptionDefinition? captured = null;
        A.CallTo(() => _store.OrdinalsEnabled).Returns(true);
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Invokes(call => captured = call.GetArgument<PersistentSubscriptionDefinition>(0));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        await client.CreateAsync(new CreateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromStart = new(), StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal } }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        captured.ShouldNotBeNull().Settings.Start.Kind.ShouldBe(StreamPositionKind.Ordinal);
    }

    [Fact]
    public async Task Create_UnderOrdinalNumberingOnAPlainStream_ShouldRejectBeforeTouchingTheStore()
    {
        // Arrange
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal } }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Create_WithAFilterOnAll_ShouldStoreTheFilterWithThePersistentSubscription()
    {
        // Arrange
        PersistentSubscriptionDefinition? captured = null;
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Invokes(call => captured = call.GetArgument<PersistentSubscriptionDefinition>(0));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        await client.CreateAsync(new CreateRequest { Stream = "$all", Name = "orders", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromStart = new(), Filter = StreamFilter.Prefix("orders-").ToWire() } }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var filter = captured.ShouldNotBeNull().Settings.Filter.ShouldNotBeNull();
        filter.Target.ShouldBe(EventFilterTarget.StreamName);
        filter.Prefixes.ShouldBe(["orders-"]);
    }

    [Fact]
    public async Task Create_WithAFilterOnAnythingButAll_ShouldRefuseAsNotSupportedBeforeTouchingTheStore()
    {
        // Arrange
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var onAStream = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { Filter = EventTypeFilter.Prefix("order").ToWire() } }, cancellationToken: TestContext.Current.CancellationToken));
        var unrunnable = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "$all", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { Filter = new Filter { EventType = new Expression { Regex = "(" } } } }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        onAStream.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        onAStream.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("STREAM_OPERATION_NOT_SUPPORTED");
        unrunnable.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        unrunnable.Status.Detail.ShouldContain("regular expression");
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Create_UnderOrdinalNumberingWithoutOrdinals_ShouldFailAsNotEnabled()
    {
        // Arrange
        A.CallTo(() => _store.OrdinalsEnabled).Returns(false);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "$et-order_placed", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal } }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.FailedPrecondition);
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("ORDINALS_NOT_ENABLED");
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Create_OverAMetadataStream_ShouldRefuseAsNotSupportedNamingTheOperation()
    {
        // Arrange
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "$$orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        var info = exception.GetRpcStatus()?.GetDetail<ErrorInfo>();
        info?.Reason.ShouldBe("STREAM_OPERATION_NOT_SUPPORTED");
        info?.Metadata["stream"].ShouldBe("$$orders-1");
        info?.Metadata["operation"].ShouldBe("persistent_subscription");
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Create_WhenThePersistentSubscriptionExists_ShouldFailAsAlreadyExists()
    {
        // Arrange
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).ThrowsAsync(new PersistentSubscriptionExistsException("orders-1", "billing"));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.AlreadyExists);
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_EXISTS");
    }

    [Fact]
    public async Task Delete_WhenThePersistentSubscriptionIsMissing_ShouldFailAsNotFound()
    {
        // Arrange
        A.CallTo(() => _subscriptions.DeleteAsync("orders-1", "billing", A<CancellationToken>._)).Returns(false);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.DeleteAsync(new DeletePersistentSubscriptionRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task ReplayParked_WhenTheRequestStatesAKindThatIsNotThePersistentSubscriptions_ShouldRefuseItAndTakeThePersistentSubscriptionsOwn()
    {
        // Arrange: a subscription over a stream counts in revisions.
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default));
        A.CallTo(() => _subscriptions.ReplayAsync(A<Guid>._, StreamPosition.Revision.From(7), A<DateTimeOffset>._, A<CancellationToken>._)).Returns(1);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var own = await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Position = 7, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Revision }, cancellationToken: TestContext.Current.CancellationToken);
        var refused = await Should.ThrowAsync<RpcException>(async () => await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Position = 7, StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        own.Replayed.ShouldBe(1);
        refused.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        refused.Status.Detail.ShouldContain("Revision");
    }

    [Fact]
    public async Task ReplayParked_ShouldMoveAllOrOneToTheOutboxAndFailWhenTheOneIsMissing()
    {
        // Arrange
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default));
        A.CallTo(() => _subscriptions.ReplayAsync(A<Guid>._, null, A<DateTimeOffset>._, A<CancellationToken>._)).Returns(3);
        A.CallTo(() => _subscriptions.ReplayAsync(A<Guid>._, StreamPosition.Revision.From(7), A<DateTimeOffset>._, A<CancellationToken>._)).Returns(0);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var all = await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken);
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Position = 7 }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        all.Replayed.ShouldBe(3);
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PARKED_MESSAGE_NOT_FOUND");
    }

    [Fact]
    public async Task ReplayParked_BeforeANumber_ShouldMoveThoseBelowItInThePersistentSubscriptionsNumbering()
    {
        // Arrange: a subscription over a category by position.
        var definition = new PersistentSubscriptionDefinition("$ce-orders", "billing", PersistentSubscriptionSettings.Default);
        A.CallTo(() => _subscriptions.GetAsync("$ce-orders", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.ReplayBeforeAsync(definition.Id, StreamPosition.Sequence.From(500), A<DateTimeOffset>._, A<CancellationToken>._)).Returns(4);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var response = await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "$ce-orders", Name = "billing", Before = 500 }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        response.Replayed.ShouldBe(4);
        A.CallTo(() => _subscriptions.ReplayAsync(A<Guid>._, A<StreamPosition?>._, A<DateTimeOffset>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task ListParked_ShouldGiveEachMessageItsNumberInThePersistentSubscriptionsNumberingAPageAtATime()
    {
        // Arrange: a subscription over a category under ordinal numbering; a parked row keeps all three numbers.
        var definition = new PersistentSubscriptionDefinition("$ce-orders", "billing", PersistentSubscriptionSettings.Default with { Start = StreamPosition.Ordinal.End });
        var eventId = Guid.NewGuid();
        A.CallTo(() => _subscriptions.GetAsync("$ce-orders", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.ListParkedAsync(definition.Id, StreamPosition.Ordinal.From(8), 2, A<CancellationToken>._))
            .Returns(new List<SubscriptionParkedMessage> { new(definition.Id, 900, 3, 8, eventId, "poison", 2, Created) });
        A.CallTo(() => _subscriptions.ListParkedAsync(definition.Id, StreamPosition.Ordinal.Start, PersistentSubscriptionManager.DefaultPageSize, A<CancellationToken>._))
            .Returns(new List<SubscriptionParkedMessage>());
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var page = (await client.ListParkedAsync(new ListMessagesRequest { Stream = "$ce-orders", Name = "billing", After = 7, Limit = 2 }, cancellationToken: TestContext.Current.CancellationToken)).Messages;
        var byDefault = (await client.ListParkedAsync(new ListMessagesRequest { Stream = "$ce-orders", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Messages;
        var tooMany = await Should.ThrowAsync<RpcException>(async () => await client.ListParkedAsync(new ListMessagesRequest { Stream = "$ce-orders", Name = "billing", Limit = PersistentSubscriptionManager.MaxPageSize + 1 }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var message = page.ShouldHaveSingleItem();
        message.Position.ShouldBe(8);
        message.Sequence.ShouldBe(900);
        message.Revision.ShouldBe(3);
        message.EventId.ShouldBe(eventId.ToString("D"));
        message.Reason.ShouldBe("poison");
        message.RetryCount.ShouldBe(2);
        message.ParkedAt.ToDateTimeOffset().ShouldBe(Created);
        byDefault.ShouldBeEmpty();
        tooMany.StatusCode.ShouldBe(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task ListOutbox_ShouldGiveEachMessageItsNumberAndWhenItIsDue()
    {
        // Arrange: a subscription over a plain stream counts by revision.
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default);
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.ListOutboxAsync(definition.Id, StreamPosition.Revision.Start, 50, A<CancellationToken>._))
            .Returns(new List<SubscriptionOutboxMessage> { new(definition.Id, 900, 3, null, Guid.NewGuid(), "poison", 2, Created) });
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "nobody", A<CancellationToken>._)).Returns((PersistentSubscriptionDefinition?)null);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var messages = (await client.ListOutboxAsync(new ListMessagesRequest { Stream = "orders-1", Name = "billing", Limit = 50 }, cancellationToken: TestContext.Current.CancellationToken)).Messages;
        var missing = await Should.ThrowAsync<RpcException>(async () => await client.ListOutboxAsync(new ListMessagesRequest { Stream = "orders-1", Name = "nobody" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var message = messages.ShouldHaveSingleItem();
        message.Position.ShouldBe(3);
        message.Sequence.ShouldBe(900);
        message.DueAt.ToDateTimeOffset().ShouldBe(Created);
        missing.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task SkipParked_ShouldRemoveAllOneOrThoseBelowANumberAndFailWhenTheOneIsMissing()
    {
        // Arrange: skipping needs no running subscription, so it never asks who holds the lease.
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default);
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.SkipAsync(definition.Id, null, null, A<CancellationToken>._)).Returns(5);
        A.CallTo(() => _subscriptions.SkipAsync(definition.Id, StreamPosition.Revision.From(7), null, A<CancellationToken>._)).Returns(1);
        A.CallTo(() => _subscriptions.SkipAsync(definition.Id, StreamPosition.Revision.From(9), null, A<CancellationToken>._)).Returns(0);
        A.CallTo(() => _subscriptions.SkipAsync(definition.Id, null, StreamPosition.Revision.From(4), A<CancellationToken>._)).Returns(0);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var all = await client.SkipParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken);
        var one = await client.SkipParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Position = 7 }, cancellationToken: TestContext.Current.CancellationToken);
        var before = await client.SkipParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Before = 4 }, cancellationToken: TestContext.Current.CancellationToken);
        var missing = await Should.ThrowAsync<RpcException>(async () => await client.SkipParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", Position = 9 }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert: none below a number is an answer, zero; one that is not there is an error.
        all.Skipped.ShouldBe(5);
        one.Skipped.ShouldBe(1);
        before.Skipped.ShouldBe(0);
        missing.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PARKED_MESSAGE_NOT_FOUND");
        A.CallTo(() => _subscriptions.LeaseHolderAsync(A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Update_ShouldChangeWhatIsNamedKeepTheRestAndAnswerWithAllOfIt()
    {
        // Arrange: a subscription from the start of a category, by ordinal, with a retry limit of its own.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Ordinal.Start, MaxRetryCount = 3, BufferSize = 40 };
        var definition = new PersistentSubscriptionDefinition("$ce-orders", "billing", settings, 9);
        PersistentSubscriptionSettings? written = null;
        A.CallTo(() => _subscriptions.GetAsync("$ce-orders", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._))
            .Invokes(call => written = call.GetArgument<PersistentSubscriptionSettings>(1))
            .Returns(true);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act: only the message timeout and the retry limit are named.
        var response = await client.UpdateAsync(
            new UpdateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MessageTimeout = Google.Protobuf.WellKnownTypes.Duration.FromTimeSpan(TimeSpan.FromSeconds(5)), MaxRetryCount = 7 } },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var expected = settings with { MessageTimeout = TimeSpan.FromSeconds(5), MaxRetryCount = 7 };
        written.ShouldBe(expected);
        response.Settings.ToPersistentSubscriptionSettings().ShouldBe(expected);
    }

    [Fact]
    public async Task Update_WhenItNamesAZero_ShouldTakeTheRetriesAndTheConsumerLimitAway()
    {
        // Arrange: a subscription with a retry limit and a consumer limit of its own.
        var settings = PersistentSubscriptionSettings.Default with { MaxRetryCount = 3, MaxSubscriberCount = 4 };
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", settings);
        PersistentSubscriptionSettings? written = null;
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._))
            .Invokes(call => written = call.GetArgument<PersistentSubscriptionSettings>(1))
            .Returns(true);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act: a zero that is named is a setting, where a field left unset keeps its value.
        await client.UpdateAsync(
            new UpdateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 0, MaxSubscriberCount = 0 } },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        written.ShouldBe(settings with { MaxRetryCount = 0, MaxSubscriberCount = 0 });
    }

    [Fact]
    public async Task Create_WhenThePersistentSubscriptionRetriesNothing_ShouldStoreTheZero()
    {
        // Arrange
        PersistentSubscriptionDefinition? captured = null;
        A.CallTo(() => _subscriptions.CreateAsync(A<PersistentSubscriptionDefinition>._, A<CancellationToken>._)).Invokes(call => captured = call.GetArgument<PersistentSubscriptionDefinition>(0));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        await client.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 0 } }, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        captured.ShouldNotBeNull().Settings.MaxRetryCount.ShouldBe(0);
    }

    [Fact]
    public async Task Update_WhenItNamesAnotherStartOrNumbering_ShouldRefuseAndChangeNothing()
    {
        // Arrange
        var definition = new PersistentSubscriptionDefinition("$ce-orders", "billing", PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start });
        A.CallTo(() => _subscriptions.GetAsync("$ce-orders", "billing", A<CancellationToken>._)).Returns(definition);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act: the same start named again is no change; another one is, and so is another numbering.
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).Returns(true);
        await client.UpdateAsync(new UpdateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromStart = new() } }, cancellationToken: TestContext.Current.CancellationToken);
        Fake.ClearRecordedCalls(_subscriptions);
        var otherStart = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromPosition = 40 } }, cancellationToken: TestContext.Current.CancellationToken));
        var otherNumbering = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { StreamPositionKind = Protocols.Grpc.V1.StreamPositionKind.Ordinal } }, cancellationToken: TestContext.Current.CancellationToken));
        var aFilter = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "$ce-orders", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { Filter = EventTypeFilter.Prefix("order").ToWire() } }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        otherStart.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        otherStart.Status.Detail.ShouldContain("fixed when it is created");
        otherNumbering.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        aFilter.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        aFilter.Status.Detail.ShouldContain("filter is fixed when it is created");
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(A<Guid>._, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Update_WhenAnotherInstanceRunsThePersistentSubscriptionOrThePersistentSubscriptionIsGone_ShouldRefuse()
    {
        // Arrange
        var running = new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default);
        var gone = new PersistentSubscriptionDefinition("orders-2", "billing", PersistentSubscriptionSettings.Default);
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(running);
        A.CallTo(() => _subscriptions.GetAsync("orders-2", "billing", A<CancellationToken>._)).Returns(gone);
        A.CallTo(() => _subscriptions.GetAsync("orders-3", "billing", A<CancellationToken>._)).Returns((PersistentSubscriptionDefinition?)null);
        A.CallTo(() => _subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(running.Id), A<CancellationToken>._)).Returns(new LeaseHolder("other-instance", new Uri("http://other-instance:5000")));
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(gone.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).Returns(false);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        var change = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 7 };

        // Act
        var elsewhere = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "orders-1", Name = "billing", Settings = change }, cancellationToken: TestContext.Current.CancellationToken));
        var deletedMeanwhile = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "orders-2", Name = "billing", Settings = change }, cancellationToken: TestContext.Current.CancellationToken));
        var missing = await Should.ThrowAsync<RpcException>(async () => await client.UpdateAsync(new UpdateRequest { Stream = "orders-3", Name = "billing", Settings = change }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var info = elsewhere.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        info.Metadata["address"].ShouldBe("http://other-instance:5000/");
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(running.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).MustNotHaveHappened();
        deletedMeanwhile.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
        missing.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task Update_WhenConsumersAreConnectedHere_ShouldEndTheirCallsSoTheyReconnectUnderTheNewSettings()
    {
        // Arrange: two consumers connected to this instance, two events delivered between them.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start };
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", settings);
        var me = _app!.Services.GetRequiredService<PersistentSubscriptionRegistry>().InstanceId;
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.LeaseHolderAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), A<CancellationToken>._)).Returns(new LeaseHolder(me, new Uri("http://localhost")));
        A.CallTo(() => _subscriptions.UpdateSettingsAsync(definition.Id, A<PersistentSubscriptionSettings>._, A<CancellationToken>._)).Returns(true);
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, A<long?>._, A<int>._, A<CancellationToken>._))
            .ReturnsLazily(call => Task.FromResult<StreamSlice?>(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 1), call.GetArgument<long?>(2) == 0 ? [Record("orders-1", 0, 10), Record("orders-1", 1, 11)] : [])));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await call.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 1 } }, TestContext.Current.CancellationToken);
        await Next(call, 2);
        using var other = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await other.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 1 } }, TestContext.Current.CancellationToken);
        await Next(other, 2);

        // Act
        var response = await client.UpdateAsync(new UpdateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 7 } }, cancellationToken: TestContext.Current.CancellationToken);
        var ended = await Should.ThrowAsync<RpcException>(async () => await call.ResponseStream.MoveNextOrFailAsync([]));
        var otherEnded = await Should.ThrowAsync<RpcException>(async () => await other.ResponseStream.MoveNextOrFailAsync([]));

        // Assert: the change is made, and each consumer is told why its call ended.
        response.Settings.MaxRetryCount.ShouldBe(7);
        foreach (var exception in new[] { ended, otherEnded })
        {
            exception.StatusCode.ShouldBe(StatusCode.Aborted);
            var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
            info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_UPDATED");
            info.Metadata["persistent_subscription"].ShouldBe("billing");
        }
    }

    [Fact]
    public async Task Read_WithTwoConsumers_ShouldShareOneRunningPersistentSubscriptionAndHandOverWhatALeaverHeld()
    {
        // Arrange: a three-event stream, two consumers with a buffer of one each.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start };
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", settings);
        var me = _app!.Services.GetRequiredService<PersistentSubscriptionRegistry>().InstanceId;
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.DescribeAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(definition, Created, 0, 0, new LeaseHolder(me, new Uri("http://localhost"))));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, A<long?>._, A<int>._, A<CancellationToken>._))
            .ReturnsLazily(call => Task.FromResult<StreamSlice?>(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 2), call.GetArgument<long?>(2) == 0 ? [Record("orders-1", 0, 10), Record("orders-1", 1, 11), Record("orders-1", 2, 12)] : [])));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Backwards, null, 1, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 2), [Record("orders-1", 2, 12)]));
        var released = Expect(A.CallTo(() => _subscriptions.ReleaseLeaseAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), me, A<CancellationToken>._)), Task.CompletedTask);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var first = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await first.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 1 } }, TestContext.Current.CancellationToken);
        var toFirst = await Next(first, 2);
        using var second = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await second.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 1 } }, TestContext.Current.CancellationToken);
        var toSecond = await Next(second, 2);

        // Act: the owner describes both consumers; then the first leaves cleanly, and what it held goes to the second.
        var info = (await client.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;
        await first.RequestStream.CompleteAsync();
        var firstEnded = await first.ResponseStream.MoveNextOrFailAsync([]);
        await second.RequestStream.WriteAsync(new PersistentReadRequest { Ack = new Ack { Ids = { toSecond[1].Event.Event.Id } } }, TestContext.Current.CancellationToken);
        var handedOver = await Next(second, 1);
        await second.RequestStream.CompleteAsync();
        await second.ResponseStream.MoveNextOrFailAsync([]);

        // Assert
        toFirst[1].Event.Event.Revision.ShouldBe(0);
        toSecond[1].Event.Event.Revision.ShouldBe(1);
        toFirst[0].Confirmed.SubscriptionId.ShouldNotBe(toSecond[0].Confirmed.SubscriptionId);
        var live = info.Live.ShouldNotBeNull();
        live.FromOwner.ShouldBeTrue();
        live.ConsumerCount.ShouldBe(2);
        live.InFlightCount.ShouldBe(2);
        live.ConsumerBufferSize.ShouldBe(2);
        live.Consumers.Count.ShouldBe(2);
        live.Consumers.ShouldAllBe(consumer => consumer.BufferSize == 1 && consumer.InFlightCount == 1 && consumer.ConnectedAt != null);
        firstEnded.ShouldBeFalse("a clean leave ends the call without an error");
        handedOver[0].Event.Event.Revision.ShouldBe(0, "what the leaver held goes out first, ahead of the stream");
        handedOver[0].Event.RetryCount.ShouldBe(0, "a consumer leaving is not the event's fault");

        // One lease for the two, taken when the first arrived and given back when the last left.
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), me, A<Uri?>._, PersistentSubscriptionManager.LeaseDuration, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        await released;
        A.CallTo(() => _subscriptions.ReleaseLeaseAsync(PersistentSubscriptionDefinition.GetLeaseName(definition.Id), me, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _subscriptions.SaveLiveAsync(definition.Id, null, A<string>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Read_ShouldConfirmDeliverAndTurnAcknowledgementsIntoTheCheckpoint()
    {
        // Arrange: the subscription starts at the beginning of a two-event stream, with the checkpoint written on every acknowledgement.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, CheckpointUpperBound = 1, CheckpointLowerBound = 1 };
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", settings));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, 0, settings.BufferSize, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 1), [Record("orders-1", 0, 10), Record("orders-1", 1, 11)]));
        var saved = Expect(A.CallTo(() => _subscriptions.SaveCheckpointAsync(A<Guid>._, StreamPosition.Revision.Start, A<string>._, A<CancellationToken>._)), Task.FromResult(true));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);

        // Act
        await call.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 5 } }, TestContext.Current.CancellationToken);
        var messages = await Next(call, 3);
        await call.RequestStream.WriteAsync(new PersistentReadRequest { Ack = new Ack { Ids = { messages[1].Event.Event.Id } } }, TestContext.Current.CancellationToken);
        await saved;
        await call.RequestStream.CompleteAsync();

        // Assert
        messages[0].Confirmed.HasCheckpoint.ShouldBeFalse();
        messages[0].Confirmed.SubscriptionId.ShouldNotBeNullOrEmpty();
        messages[1].Event.Event.Revision.ShouldBe(0);
        messages[1].Event.RetryCount.ShouldBe(0);
        messages[2].Event.Event.Revision.ShouldBe(1);
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>.That.StartsWith("persistent-subscription:"), A<string>._, A<Uri?>._, PersistentSubscriptionManager.LeaseDuration, A<CancellationToken>._)).MustHaveHappened();
    }

    [Fact]
    public async Task Read_WhenTheStoreAnswersAnotherSpellingWithTheSamePersistentSubscription_ShouldTreatItAsThatPersistentSubscription()
    {
        // Arrange: a case-insensitive store answers "Orders-1" and "Billing" with the subscription created
        // as "orders-1" and "billing". One consumer is connected under the names it was created with.
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, MaxSubscriberCount = 1 });
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.GetAsync("Orders-1", "Billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, 0, definition.Settings.BufferSize, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 0), [Record("orders-1", 0, 10)]));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var first = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await first.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 5 } }, TestContext.Current.CancellationToken);
        await Next(first, 1);

        // Act: a second consumer and a replay, both under the other spelling.
        using var second = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await second.RequestStream.WriteUnlessEndedAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "Orders-1", Name = "Billing" } });
        var refused = await Should.ThrowAsync<RpcException>(async () => await second.ResponseStream.MoveNextOrFailAsync([]));
        await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "Orders-1", Name = "Billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken);
        await first.RequestStream.CompleteAsync();

        // Assert: the one consumer the subscription allows is taken, and everything was asked of the
        // store under the subscription's id, whatever the spelling of the request.
        var lease = $"persistent-subscription:{definition.Id:N}";
        refused.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull().Reason.ShouldBe("CONSUMER_LIMIT_REACHED");
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(lease, A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).MustHaveHappened();
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>.That.Not.IsEqualTo(lease), A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).MustNotHaveHappened();
        A.CallTo(() => _subscriptions.LeaseHolderAsync(lease, A<CancellationToken>._)).MustHaveHappened();
        A.CallTo(() => _subscriptions.ReplayAsync(definition.Id, null, A<DateTimeOffset>._, A<CancellationToken>._)).MustHaveHappened();
    }

    [Fact]
    public async Task ReplayParked_WhenAnotherInstanceRunsThePersistentSubscription_ShouldRefuseWithItsAddressAndMoveNothing()
    {
        // Arrange: the consumer is connected elsewhere, so only that instance can wake it.
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default));
        A.CallTo(() => _subscriptions.LeaseHolderAsync(A<string>.That.StartsWith("persistent-subscription:"), A<CancellationToken>._)).Returns(new LeaseHolder("other-instance", new Uri("http://other-instance:5000")));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        info.Metadata["address"].ShouldBe("http://other-instance:5000/");
        A.CallTo(() => _subscriptions.ReplayAsync(A<Guid>._, A<StreamPosition?>._, A<DateTimeOffset>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Read_WhenAnotherInstanceOwnsThePersistentSubscription_ShouldFailNamingTheOwner()
    {
        // Arrange
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default));
        A.CallTo(() => _subscriptions.AcquireLeaseAsync(A<string>.That.StartsWith("persistent-subscription:"), A<string>._, A<Uri?>._, A<TimeSpan>._, A<CancellationToken>._)).Returns(new LeaseHolder("other-instance", new Uri("http://other-instance:5000")));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);

        // Act
        await call.RequestStream.WriteUnlessEndedAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing" } });
        var exception = await Should.ThrowAsync<RpcException>(async () => await call.ResponseStream.MoveNextOrFailAsync([]));

        // Assert
        exception.StatusCode.ShouldBe(StatusCode.Unavailable);
        var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        info.Metadata["owner"].ShouldBe("other-instance");
        info.Metadata["address"].ShouldBe("http://other-instance:5000/");
    }

    [Fact]
    public async Task Read_WhenThePersistentSubscriptionIsFoundToBeAnotherInstancesWhileItRuns_ShouldEndTheCallNamingTheOwner()
    {
        // Arrange: the checkpoint is written on every acknowledgement, and the store refuses the
        // write: the lease is no longer this instance's, and another holds it.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, CheckpointUpperBound = 1, CheckpointLowerBound = 1 };
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(new PersistentSubscriptionDefinition("orders-1", "billing", settings));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, 0, settings.BufferSize, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 0), [Record("orders-1", 0, 10)]));
        A.CallTo(() => _subscriptions.SaveCheckpointAsync(A<Guid>._, StreamPosition.Revision.Start, A<string>._, A<CancellationToken>._)).Returns(false);
        A.CallTo(() => _subscriptions.LeaseHolderAsync(A<string>._, A<CancellationToken>._)).Returns(new LeaseHolder("other-instance", new Uri("http://other-instance:5000")));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);

        // Act
        await call.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 5 } }, TestContext.Current.CancellationToken);
        var messages = await Next(call, 2);
        await call.RequestStream.WriteUnlessEndedAsync(new PersistentReadRequest { Ack = new Ack { Ids = { messages[1].Event.Event.Id } } });
        var exception = await Should.ThrowAsync<RpcException>(async () => await call.ResponseStream.MoveNextOrFailAsync([]));

        // Assert: the status the contract promises, which a client follows to the owner.
        exception.StatusCode.ShouldBe(StatusCode.Unavailable);
        var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        info.Metadata["stream"].ShouldBe("orders-1");
        info.Metadata["persistent_subscription"].ShouldBe("billing");
        info.Metadata["owner"].ShouldBe("other-instance");
        info.Metadata["address"].ShouldBe("http://other-instance:5000/");
    }

    [Fact]
    public async Task Read_WhenThePersistentSubscriptionIsMissing_ShouldFailAsNotFound()
    {
        // Arrange
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "nobody", A<CancellationToken>._)).Returns((PersistentSubscriptionDefinition?)null);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);

        // Act
        await call.RequestStream.WriteUnlessEndedAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "nobody" } });
        var exception = await Should.ThrowAsync<RpcException>(async () => await call.ResponseStream.MoveNextOrFailAsync([]));

        // Assert
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task GetInfo_WhenNobodyRunsThePersistentSubscription_ShouldDescribeItFromTheStoreWithTheLastNumberOfItsStream()
    {
        // Arrange
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start, MaxRetryCount = 3 };
        A.CallTo(() => _subscriptions.DescribeAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(new PersistentSubscriptionDefinition("orders-1", "billing", settings, 4), Created, 2, 1, null));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Backwards, null, 1, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 7), [Record("orders-1", 7, 70)]));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var info = (await client.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;

        // Assert
        info.Stream.ShouldBe("orders-1");
        info.Name.ShouldBe("billing");
        info.Settings.MaxRetryCount.ShouldBe(3);
        info.CreatedAt.ToDateTimeOffset().ShouldBe(Created);
        info.Checkpoint.ShouldBe(4);
        info.ParkedCount.ShouldBe(2);
        info.OutboxCount.ShouldBe(1);
        info.Running.ShouldBeFalse();
        info.OwnerAddress.ShouldBeEmpty();
        info.LastKnownPosition.ShouldBe(7);
        info.Live.ShouldBeNull();
    }

    [Fact]
    public async Task GetInfo_WhenThePersistentSubscriptionHasNoCheckpointAndItsStreamHoldsNothing_ShouldLeaveBothNumbersOut()
    {
        // Arrange: a subscription over a category by ordinal, created and never read.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Ordinal.End };
        A.CallTo(() => _subscriptions.DescribeAsync("$ce-orders", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(new PersistentSubscriptionDefinition("$ce-orders", "billing", settings), Created, 0, 0, null));
        A.CallTo(() => _store.GetOrdinalRangeAsync(new VirtualStreamName(VirtualStreamKind.Category, "orders"), A<CancellationToken>._)).Returns((StreamRange?)null);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var info = (await client.GetInfoAsync(new GetInfoRequest { Stream = "$ce-orders", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;

        // Assert
        info.HasCheckpoint.ShouldBeFalse();
        info.HasLastKnownPosition.ShouldBeFalse();
        info.Settings.StreamPositionKind.ShouldBe(Protocols.Grpc.V1.StreamPositionKind.Ordinal);
    }

    [Fact]
    public async Task GetInfo_WhenAnotherInstanceRunsThePersistentSubscription_ShouldRefuseWithItsAddress()
    {
        // Arrange
        A.CallTo(() => _subscriptions.DescribeAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default), Created, 0, 0, new LeaseHolder("other-instance", new Uri("http://other-instance:5000"))));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var info = exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        info.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        info.Metadata["address"].ShouldBe("http://other-instance:5000/");
    }

    [Fact]
    public async Task GetInfo_WhenTheOwnerAdvertisesNoAddress_ShouldAnswerFromTheStoreAndSayItRuns()
    {
        // Arrange: there is nowhere to send the client, so what the store holds is the answer.
        A.CallTo(() => _subscriptions.DescribeAsync("$all", "audit", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(
                new PersistentSubscriptionDefinition("$all", "audit", PersistentSubscriptionSettings.Default, 12),
                Created,
                0,
                0,
                new LeaseHolder("other-instance", null),
                new PersistentSubscriptionLive(Created.AddMinutes(1), 3, 1, 10, 14, Created.AddMinutes(2), "ipv4:10.0.0.7:51234", Created.AddMinutes(3))));
        _tail.Advance(15);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var info = (await client.GetInfoAsync(new GetInfoRequest { Stream = "$all", Name = "audit" }, cancellationToken: TestContext.Current.CancellationToken)).Info;

        // Assert
        info.Running.ShouldBeTrue();
        info.OwnerAddress.ShouldBeEmpty();
        info.LastKnownPosition.ShouldBe(15);

        // What the running subscription last wrote to its row, with when it wrote it.
        var live = info.Live.ShouldNotBeNull();
        live.InFlightCount.ShouldBe(3);
        live.AwaitingRetryCount.ShouldBe(1);
        live.ConsumerBufferSize.ShouldBe(10);
        live.Checkpoint.ShouldBe(14);
        live.OldestInFlightAt.ToDateTimeOffset().ShouldBe(Created.AddMinutes(2));
        live.ConsumerAddress.ShouldBe("ipv4:10.0.0.7:51234");
        live.AsOf.ToDateTimeOffset().ShouldBe(Created.AddMinutes(3));
        live.FromOwner.ShouldBeFalse();
    }

    [Fact]
    public async Task GetInfo_WhenThePersistentSubscriptionIsMissing_ShouldFailAsNotFound()
    {
        // Arrange
        A.CallTo(() => _subscriptions.DescribeAsync("orders-1", "nobody", A<CancellationToken>._)).Returns((PersistentSubscriptionSummary?)null);
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var exception = await Should.ThrowAsync<RpcException>(async () => await client.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "nobody" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        exception.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_NOT_FOUND");
    }

    [Fact]
    public async Task GetInfo_WhenThisInstanceRunsThePersistentSubscription_ShouldAddWhatTheRunningPersistentSubscriptionKnows()
    {
        // Arrange: a consumer connected here with a buffer of five has two events delivered and none acknowledged.
        var settings = PersistentSubscriptionSettings.Default with { Start = StreamPosition.Start };
        var definition = new PersistentSubscriptionDefinition("orders-1", "billing", settings);
        var me = _app!.Services.GetRequiredService<PersistentSubscriptionRegistry>().InstanceId;
        A.CallTo(() => _subscriptions.GetAsync("orders-1", "billing", A<CancellationToken>._)).Returns(definition);
        A.CallTo(() => _subscriptions.DescribeAsync("orders-1", "billing", A<CancellationToken>._))
            .Returns(new PersistentSubscriptionSummary(definition, Created, 0, 0, new LeaseHolder(me, new Uri("http://localhost"))));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Forwards, A<long?>._, A<int>._, A<CancellationToken>._))
            .ReturnsLazily(call => Task.FromResult<StreamSlice?>(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 1), call.GetArgument<long?>(2) == 0 ? [Record("orders-1", 0, 10), Record("orders-1", 1, 11)] : [])));
        A.CallTo(() => _store.ReadAsync("orders-1", Direction.Backwards, null, 1, A<CancellationToken>._))
            .Returns(new StreamSlice(StreamRange.From(StreamPositionKind.Revision, 0, 1), [Record("orders-1", 1, 11)]));

        // The store's listing has the same subscription with numbers written a while ago, and another
        // that an instance elsewhere runs.
        var stale = new PersistentSubscriptionLive(Created, 99, 9, 5, null, null, null, Created);
        A.CallTo(() => _subscriptions.ListAsync(null, A<CancellationToken>._)).Returns(new List<PersistentSubscriptionSummary>
        {
            new(definition, Created, 0, 0, new LeaseHolder(me, new Uri("http://localhost")), stale),
            new(new PersistentSubscriptionDefinition("orders-2", "billing", PersistentSubscriptionSettings.Default), Created, 0, 0, new LeaseHolder("other-instance", null), stale),
        });
        var cleared = Expect(A.CallTo(() => _subscriptions.SaveLiveAsync(definition.Id, null, A<string>._, A<CancellationToken>._)), Task.FromResult(true));
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);
        using var call = client.Read(cancellationToken: TestContext.Current.CancellationToken);
        await call.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 5 } }, TestContext.Current.CancellationToken);
        await Next(call, 3);

        // Act
        var info = (await client.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;
        var listed = (await client.ListAsync(new ListRequest(), cancellationToken: TestContext.Current.CancellationToken)).PersistentSubscriptions;
        await call.RequestStream.CompleteAsync();

        // Assert
        info.Running.ShouldBeTrue();
        info.LastKnownPosition.ShouldBe(1);
        var live = info.Live.ShouldNotBeNull();
        live.InFlightCount.ShouldBe(2);
        live.AwaitingRetryCount.ShouldBe(0);
        live.ConsumerBufferSize.ShouldBe(5);
        live.ConnectedAt.ShouldNotBeNull();
        live.HasCheckpoint.ShouldBeFalse();
        live.OldestInFlightAt.ShouldNotBeNull();
        live.AsOf.ShouldNotBeNull();
        live.FromOwner.ShouldBeTrue();

        // The listing asks the subscription this instance runs and takes the other from its row, saying which.
        listed[0].Live.FromOwner.ShouldBeTrue();
        listed[0].Live.InFlightCount.ShouldBe(2);
        listed[1].Live.FromOwner.ShouldBeFalse();
        listed[1].Live.InFlightCount.ShouldBe(99);

        // The subscription wrote how it stands when its consumer connected, and cleared it when the consumer left.
        A.CallTo(() => _subscriptions.SaveLiveAsync(definition.Id, A<PersistentSubscriptionLive>.That.Matches(written => written != null && written.ConsumerBufferSize == 5), A<string>._, A<CancellationToken>._)).MustHaveHappened();
        await cleared;
    }

    [Fact]
    public async Task List_ShouldGiveWhatTheStoreHoldsForEachPersistentSubscriptionWithWhatARunningPersistentSubscriptionLastWrote()
    {
        // Arrange
        A.CallTo(() => _subscriptions.ListAsync(null, A<CancellationToken>._)).Returns(new List<PersistentSubscriptionSummary>
        {
            new(
                new PersistentSubscriptionDefinition("orders-1", "billing", PersistentSubscriptionSettings.Default, 9),
                Created,
                3,
                0,
                new LeaseHolder("other-instance", new Uri("http://other-instance:5000")),
                new PersistentSubscriptionLive(Created.AddMinutes(1), 2, 0, 10, 11, null, null, Created.AddMinutes(3))),
            new(new PersistentSubscriptionDefinition("orders-2", "billing", PersistentSubscriptionSettings.Default), Created, 0, 0, null),
        });
        A.CallTo(() => _subscriptions.ListAsync("orders-2", A<CancellationToken>._)).Returns(new List<PersistentSubscriptionSummary>
        {
            new(new PersistentSubscriptionDefinition("orders-2", "billing", PersistentSubscriptionSettings.Default), Created, 0, 0, null),
        });
        var client = new PersistentSubscriptions.PersistentSubscriptionsClient(_channel);

        // Act
        var all = (await client.ListAsync(new ListRequest(), cancellationToken: TestContext.Current.CancellationToken)).PersistentSubscriptions;
        var ofOne = (await client.ListAsync(new ListRequest { Stream = "orders-2" }, cancellationToken: TestContext.Current.CancellationToken)).PersistentSubscriptions;
        var badName = await Should.ThrowAsync<RpcException>(async () => await client.ListAsync(new ListRequest { Stream = "$nonsense" }, cancellationToken: TestContext.Current.CancellationToken));

        // Assert: another instance runs the first subscription and the listing says where, without sending anyone there.
        all.Count.ShouldBe(2);
        all[0].Running.ShouldBeTrue();
        all[0].OwnerAddress.ShouldBe("http://other-instance:5000/");
        all[0].Checkpoint.ShouldBe(9);
        all[0].ParkedCount.ShouldBe(3);
        all[0].HasLastKnownPosition.ShouldBeFalse();
        all[0].Live.ShouldNotBeNull().InFlightCount.ShouldBe(2);
        all[0].Live.Checkpoint.ShouldBe(11);
        all[0].Live.OldestInFlightAt.ShouldBeNull();
        all[0].Live.ConsumerAddress.ShouldBeEmpty();
        all[0].Live.AsOf.ToDateTimeOffset().ShouldBe(Created.AddMinutes(3));
        all[0].Live.FromOwner.ShouldBeFalse();
        all[1].Running.ShouldBeFalse();
        all[1].Live.ShouldBeNull();
        all[1].HasCheckpoint.ShouldBeFalse();
        ofOne.ShouldHaveSingleItem().Stream.ShouldBe("orders-2");
        badName.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("INVALID_STREAM_NAME");
    }

    private static EventRecord Record(string stream, long revision, long position) =>
        new(Guid.NewGuid(), stream, revision, position, "order_placed", Created, Encoding.UTF8.GetBytes("{}"), new JsonObject());

    private static async Task<List<PersistentReadResponse>> Next(AsyncDuplexStreamingCall<PersistentReadRequest, PersistentReadResponse> call, int count)
    {
        var messages = new List<PersistentReadResponse>();
        while (messages.Count < count && await call.ResponseStream.MoveNextOrFailAsync(messages))
        {
            messages.Add(call.ResponseStream.Current);
        }

        return messages;
    }

    /// <summary>
    /// Gives a wait for the next such call to the subscription repository, which is answered as given. The
    /// server makes the call on a task of its own, so the test waits for the call and not for a
    /// while; a call that never comes fails the test with what was expected.
    /// </summary>
    private static ExpectedCall Expect<T>(IReturnValueArgumentValidationConfiguration<T> call, T answer)
    {
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Invokes(() => called.TrySetResult()).Returns(answer);
        return new ExpectedCall(called.Task, () => call.MustHaveHappened());
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }

    /// <summary>A call the test waits for. The patience is counted from the wait, not from the arrangement.</summary>
    private sealed class ExpectedCall(Task called, Action assertMade)
    {
        public TaskAwaiter GetAwaiter() => WaitAsync().GetAwaiter();

        private async Task WaitAsync()
        {
            try
            {
                await called.WaitAsync(Patience, TestContext.Current.CancellationToken);
            }
            catch (TimeoutException)
            {
                assertMade();
            }
        }
    }
}
