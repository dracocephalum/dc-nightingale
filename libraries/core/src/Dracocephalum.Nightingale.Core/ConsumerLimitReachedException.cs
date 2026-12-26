using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>The persistent subscription already has as many consumers as it allows.</summary>
public sealed class ConsumerLimitReachedException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="ConsumerLimitReachedException"/> class.</summary>
    public ConsumerLimitReachedException()
        : this(string.Empty, string.Empty)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ConsumerLimitReachedException"/> class.</summary>
    /// <param name="message">What happened.</param>
    public ConsumerLimitReachedException(string message)
        : base(message)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="ConsumerLimitReachedException"/> class.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The underlying failure.</param>
    public ConsumerLimitReachedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="ConsumerLimitReachedException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public ConsumerLimitReachedException(string stream, string name)
        : base($"The persistent subscription already has as many consumers as it allows. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
    }

    /// <summary>Initializes a new instance of the <see cref="ConsumerLimitReachedException"/> class for a known limit.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="limit">How many consumers the persistent subscription allows at once.</param>
    public ConsumerLimitReachedException(string stream, string name, int limit)
        : base(string.Format(CultureInfo.InvariantCulture, "The persistent subscription already has the {2} consumer(s) it allows. Stream '{0}', persistent subscription '{1}'.", stream, name, limit))
    {
        Stream = stream;
        PersistentSubscription = name;
        Limit = limit;
    }

    /// <summary>Gets the stream.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }

    /// <summary>Gets how many consumers the persistent subscription allows at once, or <see langword="null"/> when it is not known.</summary>
    public int? Limit { get; }
}
