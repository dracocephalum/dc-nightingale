namespace Dracocephalum.Nightingale;

/// <summary>A persistent subscription with this name already exists on the stream.</summary>
public sealed class PersistentSubscriptionExistsException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionExistsException"/> class.</summary>
    public PersistentSubscriptionExistsException()
        : this(string.Empty, string.Empty)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionExistsException"/> class.</summary>
    /// <param name="message">What happened.</param>
    public PersistentSubscriptionExistsException(string message)
        : base(message)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionExistsException"/> class.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The underlying failure.</param>
    public PersistentSubscriptionExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionExistsException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public PersistentSubscriptionExistsException(string stream, string name)
        : base($"A persistent subscription with this name already exists on the stream. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
    }

    /// <summary>Gets the stream.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }
}
