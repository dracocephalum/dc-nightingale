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

    /// <summary>
    /// Initializes a new instance of the <see cref="PersistentSubscriptionExistsException"/> class
    /// for a create that would have been no error had the subscription there had the settings asked for.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="differingSettings">The settings in which the subscription there differs from what was asked for, as <see cref="PersistentSubscriptionSettings"/> names them.</param>
    public PersistentSubscriptionExistsException(string stream, string name, IReadOnlyList<string> differingSettings)
        : base($"A persistent subscription with this name already exists on the stream under other settings ({string.Join(", ", differingSettings ?? [])}); it was not changed. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
        DifferingSettings = differingSettings ?? [];
    }

    /// <summary>Gets the stream.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }

    /// <summary>
    /// Gets the settings in which the subscription there differs from what a create asked for,
    /// where the create was one that is no error over the same settings; empty otherwise.
    /// </summary>
    public IReadOnlyList<string> DifferingSettings { get; } = [];
}
