using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>
/// The persistent subscription runs in another server instance, the one holding its lease,
/// and this instance does not serve it. The owner's address, when the owner advertised one, is
/// where the same call succeeds; the client follows it on its own, the way the reference client
/// follows a not-leader answer to the leader.
/// </summary>
public sealed class PersistentSubscriptionOwnedElsewhereException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionOwnedElsewhereException"/> class.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="owner">The id of the instance that owns the subscription.</param>
    /// <param name="address">Where that instance is reached, or <see langword="null"/> when it advertised none.</param>
    public PersistentSubscriptionOwnedElsewhereException(string stream, string name, string owner, Uri? address = null)
        : base(string.Format(
            CultureInfo.InvariantCulture,
            address is null
                ? "Persistent subscription '{1}' on stream '{0}' is owned by instance {2}, which advertises no address."
                : "Persistent subscription '{1}' on stream '{0}' is owned by instance {2} at {3}.",
            stream,
            name,
            owner,
            address))
    {
        Stream = stream;
        PersistentSubscription = name;
        Owner = owner;
        Address = address;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionOwnedElsewhereException"/> class for a subscription this instance no longer owns while no instance has taken it: its lease lapsed.</summary>
    /// <param name="stream">The stream name.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public PersistentSubscriptionOwnedElsewhereException(string stream, string name)
        : base(string.Format(CultureInfo.InvariantCulture, "Persistent subscription '{1}' on stream '{0}' is no longer owned by this instance: its lease lapsed, and no instance holds it yet.", stream, name))
    {
        Stream = stream;
        PersistentSubscription = name;
        Owner = string.Empty;
    }

    /// <summary>Gets the stream name.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }

    /// <summary>Gets the id of the instance that owns the subscription, or an empty string when none does: the lease lapsed and nobody has taken it yet.</summary>
    public string Owner { get; }

    /// <summary>Gets where the owner is reached, or <see langword="null"/> when it advertised no address.</summary>
    public Uri? Address { get; }
}
