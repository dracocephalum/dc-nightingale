namespace Dracocephalum.Nightingale;

/// <summary>
/// The persistent subscription's settings were updated while this consumer was connected,
/// and its call ended so that it connects again under the new settings. Nothing is lost: what
/// the consumer had not acknowledged is delivered again after it reconnects.
/// </summary>
public sealed class PersistentSubscriptionUpdatedException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionUpdatedException"/> class.</summary>
    public PersistentSubscriptionUpdatedException()
        : this(string.Empty, string.Empty)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionUpdatedException"/> class.</summary>
    /// <param name="message">What happened.</param>
    public PersistentSubscriptionUpdatedException(string message)
        : base(message)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionUpdatedException"/> class.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The underlying failure.</param>
    public PersistentSubscriptionUpdatedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionUpdatedException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public PersistentSubscriptionUpdatedException(string stream, string name)
        : base($"The persistent subscription's settings were updated; connect again to consume under them. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
    }

    /// <summary>Gets the stream name.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }
}
