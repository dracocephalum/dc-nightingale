namespace Dracocephalum.Nightingale.Server;

/// <summary>A name that is no stream's: empty, longer than the store holds, or reserved and not one of the reserved names there are.</summary>
internal sealed class InvalidStreamNameException : ArgumentException
{
    /// <summary>Initializes a new instance of the <see cref="InvalidStreamNameException"/> class.</summary>
    /// <param name="stream">The name as given.</param>
    /// <param name="why">What is wrong with it, as the words that follow "Invalid stream name:".</param>
    public InvalidStreamNameException(string stream, string why)
        : base($"Invalid stream name: {why}.")
    {
        Stream = stream;
        Why = why;
    }

    /// <summary>Gets the name as given.</summary>
    public string Stream { get; }

    /// <summary>Gets what is wrong with the name.</summary>
    public string Why { get; }
}
