using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>
/// A value the caller sent is longer than the store holds: a stream name, an event type, a
/// correlation or causation id. The store decides, when it is asked to write the value, and what
/// it holds is measured its own way, in bytes of the encoded text rather than in characters; the
/// server does not keep a copy of the store's limits to check against first.
/// </summary>
public sealed class ValueTooLongException : ArgumentException
{
    /// <summary>Initializes a new instance of the <see cref="ValueTooLongException"/> class.</summary>
    /// <param name="what">What was too long, as a caller would call it: "stream name", "event type".</param>
    /// <param name="innerException">What the store said.</param>
    public ValueTooLongException(string what, Exception? innerException = null)
        : base(string.Format(CultureInfo.InvariantCulture, "The {0} is longer than the store holds.", what), innerException)
    {
        What = what;
    }

    /// <summary>Initializes a new instance of the <see cref="ValueTooLongException"/> class for a stream name that was too long.</summary>
    /// <param name="what">What was too long, as a caller would call it: <see cref="StreamName"/>.</param>
    /// <param name="stream">The stream name that was too long.</param>
    /// <param name="innerException">What the store said.</param>
    public ValueTooLongException(string what, string stream, Exception? innerException = null)
        : this(what, innerException)
    {
        Stream = stream ?? string.Empty;
    }

    /// <summary>Gets what was too long.</summary>
    public string What { get; }

    /// <summary>
    /// Gets the stream name that was too long, where a stream name is what was too long and the
    /// store could tell which; empty otherwise.
    /// </summary>
    public string Stream { get; } = string.Empty;

    /// <summary>What a too-long stream name is called.</summary>
    public const string StreamName = "stream name";
}
