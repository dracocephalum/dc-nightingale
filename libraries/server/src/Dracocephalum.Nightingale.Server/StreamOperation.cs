namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// What not every stream takes. A read and a subscription are not here: every stream there is a
/// name for is read and followed.
/// </summary>
internal enum StreamOperation
{
    /// <summary>An append of events, and a check of the stream's state beside one.</summary>
    Append,

    /// <summary>A reset: the stream's events hidden up to its last.</summary>
    Reset,

    /// <summary>An archive.</summary>
    Archive,

    /// <summary>A delete.</summary>
    Delete,

    /// <summary>The stream's metadata, read or set.</summary>
    Metadata,

    /// <summary>A read or a subscription under a filter.</summary>
    Filter,

    /// <summary>A read, a subscription or a persistent subscription by ordinal.</summary>
    ReadByOrdinal,

    /// <summary>A persistent subscription over the stream.</summary>
    PersistentSubscription,
}
