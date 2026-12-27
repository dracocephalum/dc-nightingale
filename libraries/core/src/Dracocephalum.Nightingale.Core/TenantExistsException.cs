using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>A tenant of that name exists.</summary>
public sealed class TenantExistsException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="TenantExistsException"/> class.</summary>
    public TenantExistsException()
        : base("A tenant of that name exists.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TenantExistsException"/> class.</summary>
    /// <param name="message">The message.</param>
    public TenantExistsException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TenantExistsException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public TenantExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private TenantExistsException(string message, string name, Exception? innerException)
        : base(message, innerException)
    {
        Name = name;
    }

    /// <summary>Gets the name of the tenant that exists, or an empty string where it is not known.</summary>
    public string Name { get; } = string.Empty;

    /// <summary>Creates the exception for a tenant by its name, which the message says and <see cref="Name"/> keeps.</summary>
    /// <param name="name">The tenant's name.</param>
    /// <param name="innerException">The cause, or <see langword="null"/>.</param>
    /// <returns>The exception to throw.</returns>
    public static TenantExistsException ForName(string name, Exception? innerException = null) =>
        new(string.Format(CultureInfo.InvariantCulture, "A tenant named '{0}' exists.", name), name ?? string.Empty, innerException);
}
