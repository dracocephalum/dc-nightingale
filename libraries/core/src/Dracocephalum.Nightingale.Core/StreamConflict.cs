using System.Globalization;

namespace Dracocephalum.Nightingale;

/// <summary>One stream of an append to several streams that was not in the state its caller expected.</summary>
/// <param name="Index">Where the condition was given: the appends in order, then the checks in order after them.</param>
/// <param name="Stream">The stream the condition was on: the stream written, a metadata stream for a metadata set, or the stream checked.</param>
/// <param name="ExpectedState">What the caller asserted.</param>
/// <param name="ActualRevision">The stream's revision, or <see langword="null"/> when it does not exist.</param>
public sealed record StreamConflict(int Index, string Stream, StreamState ExpectedState, long? ActualRevision)
{
    /// <summary>Says where a stream stands, as a conflict's message does.</summary>
    /// <param name="actualRevision">The stream's revision, or <see langword="null"/> when it does not exist.</param>
    /// <returns>The words.</returns>
    internal static string Describe(long? actualRevision) =>
        actualRevision is { } revision
            ? string.Create(CultureInfo.InvariantCulture, $"is at revision {revision}")
            : "does not exist";
}
