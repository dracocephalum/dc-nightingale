using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>No credential of that name, among those the caller may manage.</summary>
public sealed class CredentialNotFoundException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="CredentialNotFoundException"/> class.</summary>
    public CredentialNotFoundException()
        : base("The credential was not found.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CredentialNotFoundException"/> class.</summary>
    /// <param name="message">The message.</param>
    public CredentialNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CredentialNotFoundException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public CredentialNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private CredentialNotFoundException(string message, string name, Exception? innerException)
        : base(message, innerException)
    {
        Name = name;
    }

    /// <summary>Gets the name of the credential that was not found, or an empty string where it is not known.</summary>
    public string Name { get; } = string.Empty;

    /// <summary>Creates the exception for a credential by its name, which the message says and <see cref="Name"/> keeps.</summary>
    /// <param name="name">The credential's name.</param>
    /// <param name="innerException">The cause, or <see langword="null"/>.</param>
    /// <returns>The exception to throw.</returns>
    public static CredentialNotFoundException ForName(string name, Exception? innerException = null) =>
        new(string.Format(CultureInfo.InvariantCulture, "No credential named '{0}'.", name), name ?? string.Empty, innerException);
}
