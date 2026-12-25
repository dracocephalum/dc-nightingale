namespace Dracocephalum.Nightingale.Server;

/// <summary>What a stream's name is a name of, which decides how it is read and what it takes.</summary>
internal enum StreamShape
{
    /// <summary>A stream that is appended to: any name that is not reserved.</summary>
    Plain,

    /// <summary>A plain stream's metadata stream, <c>$$</c> and its name: read as the plain stream it is in the store, and written through its stream's metadata.</summary>
    Metadata,

    /// <summary>Every event, in sequence order: <c>$all</c>.</summary>
    All,

    /// <summary>A predicate over <c>$all</c>: a category, an event type, a correlation, the data events, or the first event of every stream or of a category's.</summary>
    Virtual,
}
