using System.Text.Json.Nodes;
using Dracocephalum.Nightingale.Server.Auth;

namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// What a caller may do with a stream, and the rules of doing it: who is authorized, what the
/// stream's shape supports, what the host's settings allow, and what an append may carry. It
/// knows no transport. A protocol's service parses a request into the types here, calls, and
/// writes the answer; it decides nothing itself.
/// </summary>
/// <param name="call">The call being served, which says who asks and for which tenant.</param>
/// <param name="stores">The stores of each tenant.</param>
/// <param name="options">The host's settings.</param>
internal sealed class StreamManager(CallContext call, ITenantStores stores, NightingaleOptionsBase options)
{
    /// <summary>
    /// Appends events to a stream. The events are taken as they arrive and held in full until
    /// stored, so where the host set a limit the append is refused at the first event too many,
    /// before the rest is received or anything is written.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <param name="events">The events, in order.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Where the append ended.</returns>
    /// <exception cref="AppendSizeExceededException">The append carries more events than the host allows.</exception>
    /// <exception cref="ArgumentException">The append carries no event, or one that is not well formed.</exception>
    public async Task<AppendResult> AppendAsync(string stream, StreamState expected, IAsyncEnumerable<EventData> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Append).Name;

        var held = new List<EventData>();
        await foreach (var eventData in events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (options.MaxEventsPerAppend is { } limit && held.Count == limit)
            {
                throw new AppendSizeExceededException(name, limit);
            }

            held.Add(Check(eventData));
        }

        if (held.Count == 0)
        {
            throw new ArgumentException("An append carries at least one event.");
        }

        return await store.AppendAsync(name, expected, held, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Appends to several streams in one transaction, from the parts of the append as they arrive:
    /// a stream's header, then its events; a stream's metadata; a check of a stream that is not
    /// written. Held in full until stored, so the count is refused at the first event too many.
    /// </summary>
    /// <param name="parts">The parts, in order.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Where each stream's append ended, in the order the streams were given.</returns>
    /// <exception cref="AppendSizeExceededException">The append carries more events than the host allows.</exception>
    /// <exception cref="ArgumentException">The parts are not in order, or the append as a whole is not well formed.</exception>
    public async Task<IReadOnlyList<StreamAppendResult>> AppendToStreamsAsync(IAsyncEnumerable<StreamAppendPart> parts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));

        var appends = new List<StreamAppend>();
        var checks = new List<StreamCheck>();
        (string Stream, StreamState Expected, List<EventData> Events)? open = null;
        var eventCount = 0;
        void Close()
        {
            if (open is { } stream)
            {
                appends.Add(new StreamAppend.OfEvents(stream.Stream, stream.Expected, stream.Events));
                open = null;
            }
        }

        await foreach (var part in parts.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            switch (part)
            {
                case StreamAppendPart.OfStream header:
                    Close();
                    open = (StreamDescriptor.Parse(header.Name).Require(StreamOperation.Append).Name, header.Expected, []);
                    break;
                case StreamAppendPart.OfEvent { Data: var eventData } when open is { } stream:
                    if (options.MaxEventsPerAppend is { } limit && eventCount == limit)
                    {
                        throw new AppendSizeExceededException(stream.Stream, limit);
                    }

                    stream.Events.Add(Check(eventData));
                    eventCount++;
                    break;
                case StreamAppendPart.OfEvent:
                    throw new ArgumentException("An event of an append to several streams follows the header of its stream.");
                case StreamAppendPart.OfMetadata metadata:
                    Close();
                    appends.Add(new StreamAppend.OfMetadata(StreamDescriptor.Parse(metadata.Stream).Require(StreamOperation.Metadata).Name, metadata.Expected, metadata.Value));
                    break;
                case StreamAppendPart.OfCheck check:
                    Close();
                    if (options.MaxEventsPerAppend is { } mostChecks && checks.Count == mostChecks)
                    {
                        throw new ArgumentException($"An append to several streams carries at most {mostChecks} checks.");
                    }

                    checks.Add(new StreamCheck(StreamDescriptor.Parse(check.Stream).Require(StreamOperation.Append).Name, check.Expected));
                    break;
                default:
                    throw new ArgumentException("Every part of an append to several streams is a stream's header, an event, a metadata set or a check.");
            }
        }

        Close();
        var problems = StreamAppends.FindProblems(appends, checks);
        if (problems.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", problems));
        }

        return await store.AppendToStreamsAsync(appends, checks, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resets a stream: a write of metadata, authorized as a set of it is. It hides, removes
    /// nothing, and is undone by setting the metadata, so no deletion level stands in its way.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Where the write ended.</returns>
    public async Task<AppendResult> ResetAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Reset).Name;
        return await store.ResetAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Archives a stream, where the host's deletion level reaches archiving.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is archived.</returns>
    /// <exception cref="DeletionDisabledException">The host does not allow archiving.</exception>
    public async Task ArchiveAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Archive).Name;
        RequireDeletionLevel(name, DeletionLevel.Archive);
        await store.ArchiveAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes a stream, where the host's deletion level reaches deleting.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expected">The state the stream is expected to be in.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream is deleted.</returns>
    /// <exception cref="DeletionDisabledException">The host does not allow deleting.</exception>
    public async Task DeleteAsync(string stream, StreamState expected, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Delete).Name;
        RequireDeletionLevel(name, DeletionLevel.Delete);
        await store.DeleteAsync(name, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets a stream's metadata.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The metadata, and the state to expect of it in a set.</returns>
    public async Task<StreamMetadataResult> GetMetadataAsync(string stream, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Metadata).Name;
        return await store.GetStreamMetadataAsync(name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets a stream's metadata.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expected">The state the stream's metadata is expected to be in.</param>
    /// <param name="metadata">The metadata.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Where the write ended.</returns>
    /// <exception cref="ArgumentException">A setting of the metadata is not one it may have.</exception>
    public async Task<AppendResult> SetMetadataAsync(string stream, StreamState expected, StreamMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false));
        var name = StreamDescriptor.Parse(stream).Require(StreamOperation.Metadata).Name;
        metadata.Validate();
        return await store.SetStreamMetadataAsync(name, expected, metadata, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Says what a stream supports for this caller: the kinds of position it is read in, and
    /// whether the caller may append to it, archive it and delete it here.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The capabilities.</returns>
    public async Task<StreamCapabilities> GetCapabilitiesAsync(string stream, CancellationToken cancellationToken)
    {
        var store = stores.GetStreams(await call.AuthorizeAsync(Permission.ReadEvents, cancellationToken).ConfigureAwait(false));
        var described = StreamDescriptor.Parse(stream);
        var kinds = new List<StreamPositionKind> { described.PositionKind };
        if (described.Supports(StreamOperation.ReadByOrdinal) && store.OrdinalsEnabled)
        {
            kinds.Add(StreamPositionKind.Ordinal);
        }

        // What the caller may do is asked of the authorizer, the one place that decides it, for
        // the permission each operation takes.
        var canAppend = described.Supports(StreamOperation.Append)
            && await call.IsAuthorizedAsync(Permission.WriteEvents, cancellationToken).ConfigureAwait(false);
        var mayManage = options.Deletion.Allowed >= DeletionLevel.Archive
            && await call.IsAuthorizedAsync(Permission.ManageStreams, cancellationToken).ConfigureAwait(false);
        return new StreamCapabilities(
            described.PositionKind,
            kinds,
            canAppend,
            mayManage && described.Supports(StreamOperation.Archive),
            mayManage && described.Supports(StreamOperation.Delete) && options.Deletion.Allowed >= DeletionLevel.Delete);
    }

    /// <summary>
    /// Checks what an event carries: a type; JSON data, binary data or both, never neither; and a
    /// content type for the binary data only beside binary data, as a string. Neither body is
    /// parsed here; the JSON is the store's to read, and the binary data is nobody's.
    /// </summary>
    private static EventData Check(EventData eventData)
    {
        if (string.IsNullOrEmpty(eventData.Type))
        {
            throw new ArgumentException("Every event needs a type.");
        }

        if (eventData.Data.IsEmpty && eventData.BinaryData.IsEmpty)
        {
            throw new ArgumentException("An event carries JSON data, binary data, or both.");
        }

        if (eventData.Metadata is null || !eventData.Metadata.TryGetPropertyValue(MetadataKeys.BinaryContentType, out var contentType))
        {
            return eventData;
        }

        if (eventData.BinaryData.IsEmpty)
        {
            throw new ArgumentException($"{MetadataKeys.BinaryContentType} describes binary data, and the event carries none.");
        }

        if (contentType is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length == 0)
        {
            throw new ArgumentException($"{MetadataKeys.BinaryContentType} is a media type, a non-empty string.");
        }

        return eventData;
    }

    /// <summary>Refuses an operation the host's deletion level does not reach; each level allows what the levels below it allow.</summary>
    private void RequireDeletionLevel(string stream, DeletionLevel operation)
    {
        if (options.Deletion.Allowed < operation)
        {
            throw DeletionDisabledException.ForOperation(stream, operation.ToString(), options.Deletion.Allowed.ToString());
        }
    }
}
