using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>A credential of that name exists.</summary>
public sealed class CredentialExistsException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="CredentialExistsException"/> class.</summary>
    public CredentialExistsException()
        : base("A credential of that name exists.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CredentialExistsException"/> class.</summary>
    /// <param name="message">The message.</param>
    public CredentialExistsException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CredentialExistsException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public CredentialExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private CredentialExistsException(string message, string name, Exception? innerException)
        : base(message, innerException)
    {
        Name = name;
    }

    /// <summary>Gets the name of the credential that exists, or an empty string where it is not known.</summary>
    public string Name { get; } = string.Empty;

    /// <summary>Creates the exception for a credential by its name, which the message says and <see cref="Name"/> keeps.</summary>
    /// <param name="name">The credential's name.</param>
    /// <param name="innerException">The cause, or <see langword="null"/>.</param>
    /// <returns>The exception to throw.</returns>
    public static CredentialExistsException ForName(string name, Exception? innerException = null) =>
        new(string.Format(CultureInfo.InvariantCulture, "A credential named '{0}' exists.", name), name ?? string.Empty, innerException);
}
