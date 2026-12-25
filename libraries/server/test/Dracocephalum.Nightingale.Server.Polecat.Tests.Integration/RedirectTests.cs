using System.Net;

using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Polecat.Tests.Integration;

/// <summary>
/// Two instances over one store, each listening on a loopback port of its own. A persistent subscription runs in
/// the instance its consumer connected to, whose derived address is written with the lease; the
/// other instance refuses a call for that persistent subscription with that address, so a caller can go there,
/// and a replay that goes there wakes the consumer. Driven with the generated stubs, so the
/// server side is what is tested; the client's own following of the address is unit-tested in
/// its component.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RedirectTests : IAsyncLifetime
{
    private readonly string _name = TestDatabases.NewName();
    private readonly List<WebApplication> _instances = [];
    private readonly List<GrpcChannel> _channels = [];

    public async ValueTask InitializeAsync() => await TestDatabases.ProvisionAsync(_name);

    public async ValueTask DisposeAsync()
    {
        foreach (var channel in _channels)
        {
            channel.Dispose();
        }

        foreach (var instance in _instances)
        {
            await instance.StopAsync();
            await instance.DisposeAsync();
        }

        await TestDatabases.DropAsync(_name);
    }

    [Fact]
    public async Task Read_AgainstTheInstanceThatDoesNotRunThePersistentSubscription_ShouldRefuseWithTheOwnersAddressWhereTheCallSucceeds()
    {
        // Arrange: the first instance initializes the store; the second finds it. A consumer
        // connects to the first, so the first runs the persistent subscription and its address is on the lease.
        var (first, firstAddress) = await StartInstanceAsync();
        var (second, _) = await StartInstanceAsync();
        var streams = new Streams.StreamsClient(ChannelTo(firstAddress));
        var onFirst = new PersistentSubscriptions.PersistentSubscriptionsClient(ChannelTo(firstAddress));
        var onSecond = new PersistentSubscriptions.PersistentSubscriptionsClient(ChannelTo(second));
        await AppendAsync(streams, "orders-1", "order_placed", "order_paid");
        await onFirst.CreateAsync(new CreateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { FromStart = new() } }, cancellationToken: TestContext.Current.CancellationToken);
        using var consumer = onFirst.Read(cancellationToken: TestContext.Current.CancellationToken);
        await consumer.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing", BufferSize = 5 } }, TestContext.Current.CancellationToken);
        (await NextAsync(consumer)).ContentCase.ShouldBe(PersistentReadResponse.ContentOneofCase.Confirmed);
        var placed = (await NextAsync(consumer)).Event.Event;
        var paid = (await NextAsync(consumer)).Event.Event;
        await consumer.RequestStream.WriteAsync(new PersistentReadRequest { Nack = new Nack { Ids = { placed.Id }, Action = Protocols.Grpc.V1.NackAction.Park, Reason = "poison" } }, TestContext.Current.CancellationToken);
        await consumer.RequestStream.WriteAsync(new PersistentReadRequest { Ack = new Ack { Ids = { paid.Id } } }, TestContext.Current.CancellationToken);

        // Act: a second consumer and a replay, both asked of the instance that does not run the
        // persistent subscription, are refused with the first instance's address; the replay repeated there wakes
        // the consumer, which receives the parked event again.
        var refusedRead = await Should.ThrowAsync<RpcException>(async () =>
        {
            using var call = onSecond.Read(cancellationToken: TestContext.Current.CancellationToken);
            try
            {
                await call.RequestStream.WriteAsync(new PersistentReadRequest { Options = new PersistentReadOptions { Stream = "orders-1", Name = "billing" } }, TestContext.Current.CancellationToken);
            }
            catch (RpcException)
            {
                // The server may have refused before the write returned; the response says why, in full.
            }

            await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);
        });
        var refusedReplay = await Should.ThrowAsync<RpcException>(async () =>
            await onSecond.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken));
        var address = new Uri(Detail(refusedReplay).Metadata["address"]);
        var replayed = await ReplayWhenParkedAsync(new PersistentSubscriptions.PersistentSubscriptionsClient(ChannelTo(address)));
        var again = (await NextAsync(consumer)).Event;

        // The persistent subscription's info follows the same rule, and the listing does not: any instance lists
        // the persistent subscription and says where it runs.
        var refusedInfo = await Should.ThrowAsync<RpcException>(async () =>
            await onSecond.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken));
        var info = (await onFirst.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;
        var listed = (await onSecond.ListAsync(new ListRequest { Stream = "orders-1" }, cancellationToken: TestContext.Current.CancellationToken)).PersistentSubscriptions;
        var listedByOwner = (await onFirst.ListAsync(new ListRequest { Stream = "orders-1" }, cancellationToken: TestContext.Current.CancellationToken)).PersistentSubscriptions;

        var leaseAddress = await TestDatabases.ScalarAsync<string>(_name, "SELECT OwnerAddress FROM nightingale.Lease WHERE [Name] LIKE 'persistent-subscription:%'");

        // A change of settings follows the replay's rule: asked of the other instance it is
        // refused with the owner's address; made at the owner it ends the consumer's call, and
        // the persistent subscription is then nobody's, with its new setting, for any instance to describe.
        var refusedUpdate = await Should.ThrowAsync<RpcException>(async () =>
            await onSecond.UpdateAsync(new UpdateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 7 } }, cancellationToken: TestContext.Current.CancellationToken));
        var updated = await onFirst.UpdateAsync(new UpdateRequest { Stream = "orders-1", Name = "billing", Settings = new Protocols.Grpc.V1.PersistentSubscriptionSettings { MaxRetryCount = 7 } }, cancellationToken: TestContext.Current.CancellationToken);
        var ended = await Should.ThrowAsync<RpcException>(async () =>
        {
            while (await consumer.ResponseStream.MoveNext(TestContext.Current.CancellationToken))
            {
                // Whatever was still on its way to the consumer comes before the end of the call.
            }
        });
        var afterUpdate = await InfoOnceReleasedAsync(onSecond);

        // Assert
        Detail(refusedRead).Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        Detail(refusedRead).Metadata["address"].ShouldBe(firstAddress.ToString());
        address.ShouldBe(firstAddress);
        replayed.ShouldBe(1);
        again.Event.Id.ShouldBe(placed.Id);
        Detail(refusedInfo).Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        Detail(refusedInfo).Metadata["address"].ShouldBe(firstAddress.ToString());
        info.Running.ShouldBeTrue();
        info.OwnerAddress.ShouldBe(firstAddress.ToString());
        info.LastKnownPosition.ShouldBe(1);
        info.Live.ShouldNotBeNull().ConsumerBufferSize.ShouldBe(5);
        info.Live.InFlightCount.ShouldBe(1);
        listed.ShouldHaveSingleItem().Running.ShouldBeTrue();
        listed[0].OwnerAddress.ShouldBe(firstAddress.ToString());

        // The listing has the persistent subscription's numbers as the subscription last wrote them to its row.
        listed[0].Live.ShouldNotBeNull().ConsumerBufferSize.ShouldBe(5);
        listed[0].Live.ConsumerAddress.ShouldNotBeEmpty();
        info.Live.ConsumerAddress.ShouldBe(listed[0].Live.ConsumerAddress);

        // Asked of the instance that does not run the persistent subscription, the numbers are the stored ones;
        // asked of the one that does, in a listing as in the info, they are the persistent subscription's own.
        listed[0].Live.FromOwner.ShouldBeFalse();
        info.Live.FromOwner.ShouldBeTrue();
        listedByOwner.ShouldHaveSingleItem().Live.ShouldNotBeNull().FromOwner.ShouldBeTrue();
        leaseAddress.ShouldBe(firstAddress.ToString());
        Detail(refusedUpdate).Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_OWNED_ELSEWHERE");
        Detail(refusedUpdate).Metadata["address"].ShouldBe(firstAddress.ToString());
        updated.Settings.MaxRetryCount.ShouldBe(7);
        Detail(ended).Reason.ShouldBe("PERSISTENT_SUBSCRIPTION_UPDATED");
        afterUpdate.Running.ShouldBeFalse();
        afterUpdate.Settings.MaxRetryCount.ShouldBe(7);
        afterUpdate.Live.ShouldBeNull();
        _ = first;
    }

    private static ErrorInfo Detail(RpcException exception) =>
        exception.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();

    private static async Task<PersistentReadResponse> NextAsync(AsyncDuplexStreamingCall<PersistentReadRequest, PersistentReadResponse> call)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        (await call.ResponseStream.MoveNext(timeout.Token)).ShouldBeTrue("the call ended before the expected message");
        return call.ResponseStream.Current;
    }

    private static async Task AppendAsync(Streams.StreamsClient streams, string stream, params string[] types)
    {
        using var call = streams.Append(cancellationToken: TestContext.Current.CancellationToken);
        await call.RequestStream.WriteAsync(new AppendRequest { Options = new AppendOptions { Stream = stream, ExpectedRevision = -1 } }, TestContext.Current.CancellationToken);
        foreach (var type in types)
        {
            await call.RequestStream.WriteAsync(new AppendRequest { Event = new ProposedEvent { Id = Guid.NewGuid().ToString("D"), EventType = type, Data = Google.Protobuf.ByteString.CopyFromUtf8("{}") } }, TestContext.Current.CancellationToken);
        }

        await call.RequestStream.CompleteAsync();
        await call.ResponseAsync;
    }

    /// <summary>Describes the persistent subscription once its consumer's instance has let go of it, which it does a moment after the call ends.</summary>
    private static async Task<Protocols.Grpc.V1.PersistentSubscriptionInfo> InfoOnceReleasedAsync(PersistentSubscriptions.PersistentSubscriptionsClient anyInstance)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var info = (await anyInstance.GetInfoAsync(new GetInfoRequest { Stream = "orders-1", Name = "billing" }, cancellationToken: TestContext.Current.CancellationToken)).Info;
                if (!info.Running || attempt >= 100)
                {
                    return info;
                }
            }
            catch (RpcException) when (attempt < 100)
            {
                // Still held: refused with the owner's address.
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Replays the parked message once the park, asked for one-way, has landed.</summary>
    private static async Task<int> ReplayWhenParkedAsync(PersistentSubscriptions.PersistentSubscriptionsClient owner)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await owner.ReplayParkedAsync(new ParkedMessagesRequest { Stream = "orders-1", Name = "billing", All = new() }, cancellationToken: TestContext.Current.CancellationToken);
            if (response.Replayed > 0 || attempt >= 100)
            {
                return response.Replayed;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private async Task<(WebApplication Instance, Uri Address)> StartInstanceAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddNightingaleServer();
        builder.Services.AddNightingalePolecat(TestDatabases.ConnectionStringFor(_name), TestAuth.Off(TestDatabases.FastBoot()));
        var instance = builder.Build();
        instance.MapNightingaleServer();
        await instance.StartAsync(TestContext.Current.CancellationToken);
        _instances.Add(instance);
        var address = instance.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (instance, new Uri(address));
    }

    private GrpcChannel ChannelTo(Uri address)
    {
        var channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions { HttpHandler = new SocketsHttpHandler { UseProxy = false } });
        _channels.Add(channel);
        return channel;
    }

    private GrpcChannel ChannelTo(WebApplication instance) =>
        ChannelTo(new Uri(instance.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
}
