namespace Dracocephalum.Nightingale;

/// <summary>No such persistent subscription.</summary>
public sealed class PersistentSubscriptionNotFoundException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionNotFoundException"/> class.</summary>
    public PersistentSubscriptionNotFoundException()
        : this(string.Empty, string.Empty)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionNotFoundException"/> class.</summary>
    /// <param name="message">What happened.</param>
    public PersistentSubscriptionNotFoundException(string message)
        : base(message)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionNotFoundException"/> class.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The underlying failure.</param>
    public PersistentSubscriptionNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionNotFoundException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public PersistentSubscriptionNotFoundException(string stream, string name)
        : base($"No such persistent subscription. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
    }

    /// <summary>Gets the stream.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }
}
