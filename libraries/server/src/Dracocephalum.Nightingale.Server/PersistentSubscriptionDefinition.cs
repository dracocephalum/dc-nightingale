using Dracocephalum.Nightingale.Server.Data;

namespace Dracocephalum.Nightingale.Server;

/// <summary>A persistent subscription as the store keeps it.</summary>
/// <param name="Stream">The stream, <c>$all</c>, or a virtual stream.</param>
/// <param name="Name">The persistent subscription's name, unique per stream.</param>
/// <param name="Settings">The settings.</param>
/// <param name="Checkpoint">The last position every event up to which is done, in the kind the subscription counts in; <see langword="null"/> when none is yet.</param>
internal sealed record PersistentSubscriptionDefinition(string Stream, string Name, PersistentSubscriptionSettings Settings, StreamPosition? Checkpoint = null)
{
    /// <summary>
    /// Gets the subscription's id: made when the definition is, written with the row, and what the subscription
    /// is known by from then on. The names find a subscription; the id is the subscription, so its parked
    /// messages, its outbox and its lease never depend on how a name is spelt or compared.
    /// </summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>
    /// Gets the id the store keeps for the subscription's tenant: set from the row when a subscription is read,
    /// so its runtime resolves the tenant's stores and a disabled tenant stops its subscriptions alone.
    /// A subscription repository writes its own tenant on creation, whatever a new definition says here.
    /// </summary>
    public string TenantId { get; init; } = Tenant.DefaultStoreTenantId;

    /// <summary>Gets the name of the lease a subscription runs under, which goes by its id.</summary>
    /// <param name="subscriptionId">The subscription's id.</param>
    /// <returns>The name.</returns>
    public static string GetLeaseName(Guid subscriptionId) => "persistent-subscription:" + subscriptionId.ToString("N");

    /// <summary>
    /// Says the kind of position the subscription goes by, which is the number of a parked message it is
    /// addressed by: ordinals where the subscription was created by ordinal, and else the kind its
    /// stream is read in, which the stream's name says as it does for a read.
    /// </summary>
    /// <returns>The kind; never <see cref="StreamPositionKind.Any"/>.</returns>
    public StreamPositionKind GetPositionKind() => GetPositionKind(Stream, Settings.Start.Kind);

    /// <summary>Says the kind of position a subscription goes by, from what its row keeps.</summary>
    /// <param name="stream">The subscription's stream.</param>
    /// <param name="startKind">The kind its start was given in.</param>
    /// <returns>The kind; never <see cref="StreamPositionKind.Any"/>.</returns>
    public static StreamPositionKind GetPositionKind(string stream, StreamPositionKind startKind) =>
        startKind == StreamPositionKind.Ordinal ? StreamPositionKind.Ordinal : StreamDescriptor.Parse(stream).PositionKind;
}
