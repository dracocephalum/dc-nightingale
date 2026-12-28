using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>
/// The server refused a delete or a tombstone because its host has not enabled that kind of
/// deletion. Off by default: a store that never deletes keeps every event a consumer may still
/// need, and enabling deletion is a deliberate decision of the operator, not of the caller.
/// </summary>
public sealed class DeletionDisabledException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="DeletionDisabledException"/> class.</summary>
    public DeletionDisabledException()
        : this("Deletion is disabled on this server.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DeletionDisabledException"/> class.</summary>
    /// <param name="message">What was refused.</param>
    public DeletionDisabledException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DeletionDisabledException"/> class.</summary>
    /// <param name="message">What was refused.</param>
    /// <param name="innerException">The underlying failure.</param>
    public DeletionDisabledException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private DeletionDisabledException(string message, string stream, string operation, string allowed)
        : base(message)
    {
        Stream = stream;
        Operation = operation;
        Allowed = allowed;
    }

    /// <summary>Gets the stream the operation was refused on; empty where the exception was made from a message.</summary>
    public string Stream { get; } = string.Empty;

    /// <summary>Gets what was refused, as the host's setting names it: <c>Archive</c> or <c>Delete</c>; empty where the exception was made from a message.</summary>
    public string Operation { get; } = string.Empty;

    /// <summary>Gets the level of deletion the host allows, as its setting names it; empty where the exception was made from a message.</summary>
    public string Allowed { get; } = string.Empty;

    /// <summary>Creates the exception for an operation on a stream, which the message says with the level the host allows.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="operation">What was refused, as the host's setting names it.</param>
    /// <param name="allowed">The level the host allows, as its setting names it.</param>
    /// <param name="message">The message, where a server already said it; <see langword="null"/> to say it from the rest.</param>
    /// <returns>The exception to throw.</returns>
    public static DeletionDisabledException ForOperation(string stream, string operation, string allowed, string? message = null) =>
        new(
            message ?? string.Format(CultureInfo.InvariantCulture, "{0} is disabled on this server: Nightingale:Deletion:Allowed is {1}, and {0} needs {0} or above.", operation, allowed),
            stream ?? string.Empty,
            operation ?? string.Empty,
            allowed ?? string.Empty);
}
