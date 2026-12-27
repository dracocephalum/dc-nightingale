using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>No parked message at that position in the persistent subscription.</summary>
public sealed class ParkedMessageNotFoundException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="ParkedMessageNotFoundException"/> class.</summary>
    public ParkedMessageNotFoundException()
        : this(string.Empty, string.Empty)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ParkedMessageNotFoundException"/> class.</summary>
    /// <param name="message">What happened.</param>
    public ParkedMessageNotFoundException(string message)
        : base(message)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="ParkedMessageNotFoundException"/> class.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The underlying failure.</param>
    public ParkedMessageNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
        Stream = string.Empty;
        PersistentSubscription = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="ParkedMessageNotFoundException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    public ParkedMessageNotFoundException(string stream, string name)
        : base($"No parked message at that position in the persistent subscription. Stream '{stream}', persistent subscription '{name}'.")
    {
        Stream = stream;
        PersistentSubscription = name;
    }

    /// <summary>Initializes a new instance of the <see cref="ParkedMessageNotFoundException"/> class.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The position no parked message is at.</param>
    public ParkedMessageNotFoundException(string stream, string name, StreamPosition position)
        : base(string.Format(CultureInfo.InvariantCulture, "No parked message at position {2} in the persistent subscription. Stream '{0}', persistent subscription '{1}'.", stream, name, position.IsEnd ? "End" : position.Value.ToString(CultureInfo.InvariantCulture)))
    {
        Stream = stream;
        PersistentSubscription = name;
        Position = position;
    }

    /// <summary>Gets the stream.</summary>
    public string Stream { get; }

    /// <summary>Gets the persistent subscription's name.</summary>
    public string PersistentSubscription { get; }

    /// <summary>Gets the position no parked message is at, or <see langword="null"/> when it is not known.</summary>
    public StreamPosition? Position { get; }
}
