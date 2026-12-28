using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;

using Status = Google.Rpc.Status;

namespace Dracocephalum.Nightingale.Server.Grpc;

/// <summary>
/// Builds the failures a service raises, in the one shape the contract promises: a rich status whose
/// details hold a single <see cref="ErrorInfo"/> with the reason and the metadata that reason lists.
/// Services throw what this class returns and never construct an <see cref="RpcException"/> directly,
/// so the client can map on the reason alone.
/// </summary>
internal static class NightingaleErrors
{
    /// <summary>The stream is in a different state than the caller asserted.</summary>
    /// <param name="conflict">The conflict the store reported.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException RevisionConflict(RevisionConflictException conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);
        (string Key, string Value)[] metadata =
        [
            ("stream", conflict.Stream),
            ("expected", conflict.ExpectedState.ToInt64().ToString(CultureInfo.InvariantCulture)),
        ];

        // A stream that does not exist has no revision to say.
        return Build(
            StatusCode.FailedPrecondition,
            ErrorReason.RevisionConflict,
            conflict.Message,
            conflict.ActualRevision is { } actual ? [.. metadata, ("actual", actual.ToString(CultureInfo.InvariantCulture))] : metadata);
    }

    /// <summary>Streams of an append to several streams were not in their expected states: every one, as a typed detail beside the reason.</summary>
    /// <param name="conflicts">The conflicts the store reported.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException StreamConflicts(StreamConflictsException conflicts)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        var detail = new AppendConflicts();
        foreach (var conflict in conflicts.Conflicts)
        {
            var said = new AppendConflict { Index = conflict.Index, Stream = conflict.Stream, ExpectedRevision = conflict.ExpectedState.ToInt64() };
            if (conflict.ActualRevision is { } actual)
            {
                said.ActualRevision = actual;
            }

            detail.Conflicts.Add(said);
        }

        return Build(
            StatusCode.FailedPrecondition,
            ErrorReason.StreamConflicts,
            conflicts.Message,
            [detail],
            ("count", conflicts.Conflicts.Count.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The stream was soft-deleted.</summary>
    /// <param name="stream">The stream name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException StreamDeleted(string stream) =>
        Build(StatusCode.FailedPrecondition, ErrorReason.StreamDeleted, $"Stream '{stream}' has been deleted.", ("stream", stream));

    /// <summary>The stream does not exist, where the operation needs it to.</summary>
    /// <param name="stream">The stream name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException StreamNotFound(string stream) =>
        Build(StatusCode.NotFound, ErrorReason.StreamNotFound, $"Stream '{stream}' was not found.", ("stream", stream));

    /// <summary>The stream name is empty, too long, or reserved where a plain stream is required.</summary>
    /// <param name="stream">The stream name as received.</param>
    /// <param name="why">What is wrong with it.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException InvalidStreamName(string stream, string why) =>
        Build(StatusCode.InvalidArgument, ErrorReason.InvalidStreamName, $"Invalid stream name: {why}.", ("stream", stream));

    /// <summary>A stream was asked for an operation a stream of its shape does not take.</summary>
    /// <param name="refusal">The refusal, which names the stream and the operation.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException StreamOperationNotSupported(StreamOperationNotSupportedException refusal) =>
        Build(StatusCode.InvalidArgument, ErrorReason.StreamOperationNotSupported, refusal.Message, ("stream", refusal.Stream), ("operation", GetWireName(refusal.Operation)));

    /// <summary>Anything else wrong with a request.</summary>
    /// <param name="message">What is wrong.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException InvalidArgument(string message) =>
        Build(StatusCode.InvalidArgument, ErrorReason.InvalidArgument, message);

    /// <summary>The host's deletion level does not reach this operation.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="operation">What was refused, as the host's setting names it: Archive or Delete.</param>
    /// <param name="allowed">The level the host set, as its setting names it.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException DeletionDisabled(string stream, string operation, string allowed) =>
        Build(
            StatusCode.PermissionDenied,
            ErrorReason.DeletionDisabled,
            $"{operation} is disabled on this server: Nightingale:Deletion:Allowed is {allowed}, and {operation} needs {operation} or above.",
            ("stream", stream),
            ("operation", operation),
            ("allowed", allowed));

    /// <summary>A persistent subscription with that name exists on the stream.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException PersistentSubscriptionExists(string stream, string name) =>
        Build(StatusCode.AlreadyExists, ErrorReason.PersistentSubscriptionExists, $"Persistent subscription '{name}' already exists on stream '{stream}'.", ("stream", stream), ("persistent_subscription", name));

    /// <summary>A persistent subscription of that name exists on the stream under other settings than a create that tolerates one asked for.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="differingSettings">The settings that differ.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException PersistentSubscriptionExists(string stream, string name, IReadOnlyList<string> differingSettings) =>
        Build(StatusCode.AlreadyExists, ErrorReason.PersistentSubscriptionExists, $"Persistent subscription '{name}' already exists on stream '{stream}' under other settings ({string.Join(", ", differingSettings)}); it was not changed.", ("stream", stream), ("persistent_subscription", name), ("differing_settings", string.Join(",", differingSettings)));

    /// <summary>No such persistent subscription.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException PersistentSubscriptionNotFound(string stream, string name) =>
        Build(StatusCode.NotFound, ErrorReason.PersistentSubscriptionNotFound, $"Persistent subscription '{name}' was not found on stream '{stream}'.", ("stream", stream), ("persistent_subscription", name));

    /// <summary>Another instance owns the persistent subscription, or this instance no longer does; the answer names the owner and, when it advertised one, its address, so the client can go there, or neither while nobody holds the lease yet.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="holder">The owning instance and where it is reached, or <see langword="null"/> when the lease lapsed and no instance has taken it.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException PersistentSubscriptionOwnedElsewhere(string stream, string name, LeaseHolder? holder)
    {
        var message = holder is null
            ? $"Persistent subscription '{name}' on stream '{stream}' is no longer owned by this instance: its lease lapsed, and no instance holds it yet."
            : holder.Address is null
                ? $"Persistent subscription '{name}' on stream '{stream}' is owned by instance {holder.Owner}, which advertises no address."
                : $"Persistent subscription '{name}' on stream '{stream}' is owned by instance {holder.Owner} at {holder.Address}.";
        return Build(StatusCode.Unavailable, ErrorReason.PersistentSubscriptionOwnedElsewhere, message, ("stream", stream), ("persistent_subscription", name), ("owner", holder?.Owner ?? string.Empty), ("address", holder?.Address?.ToString() ?? string.Empty));
    }

    /// <summary>The persistent subscription has as many consumers as it allows.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="limit">The limit.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException ConsumerLimitReached(string stream, string name, int limit) =>
        Build(StatusCode.ResourceExhausted, ErrorReason.ConsumerLimitReached, $"Persistent subscription '{name}' on stream '{stream}' already has {limit} consumer(s).", ("stream", stream), ("persistent_subscription", name), ("limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The append carries more events than one append may.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="limit">The most events one append may carry.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException AppendSizeExceeded(string stream, int limit) =>
        Build(StatusCode.InvalidArgument, ErrorReason.AppendSizeExceeded, $"An append to stream '{stream}' may carry at most {limit} events; send more in several appends.", ("stream", stream), ("limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The persistent subscription's settings were changed under its consumer, whose call ends so it connects again.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException PersistentSubscriptionUpdated(string stream, string name) =>
        Build(StatusCode.Aborted, ErrorReason.PersistentSubscriptionUpdated, $"Persistent subscription '{name}' on stream '{stream}' was updated; connect again to consume under its new settings.", ("stream", stream), ("persistent_subscription", name));

    /// <summary>No parked message at that position.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="name">The persistent subscription's name.</param>
    /// <param name="position">The position.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException ParkedMessageNotFound(string stream, string name, StreamPosition position) =>
        Build(StatusCode.NotFound, ErrorReason.ParkedMessageNotFound, $"Persistent subscription '{name}' on stream '{stream}' has no parked message at position {position.Value}.", ("stream", stream), ("persistent_subscription", name), ("position", position.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Ordinal numbering was asked for on a store initialized without ordinals.</summary>
    /// <param name="stream">The virtual stream.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException OrdinalsNotEnabled(string stream) =>
        Build(StatusCode.FailedPrecondition, ErrorReason.OrdinalsNotEnabled, $"Stream '{stream}' cannot be read by ordinal: the store was not initialized with ordinals.", ("stream", stream));

    /// <summary>Ordinal numbering was asked for while the operator has the ordinal sequencer disabled; a retry does not help.</summary>
    /// <returns>The exception to throw.</returns>
    public static RpcException SequencerDisabled() =>
        Build(StatusCode.FailedPrecondition, ErrorReason.SequencerDisabled, "The ordinal sequencer is disabled: nothing is read or followed by ordinal until the server's operator enables it again.");

    /// <summary>Ordinal numbering was asked for while the ordinal sequencer is failing to number the sequence; it recovers by itself, so a retry with a back-off helps.</summary>
    /// <param name="cause">Why it fails, as the sequencer last saw it.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException SequencerFaulted(string cause) =>
        Build(StatusCode.Unavailable, ErrorReason.SequencerFaulted, "The ordinal sequencer is failing to number this sequence and is trying again: " + cause, ("cause", cause));

    /// <summary>The call's credentials were not accepted; which part was wrong is not said.</summary>
    /// <param name="message">What the client is told, which names no name and no tenant.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException AuthenticationFailed(string message) =>
        Build(StatusCode.Unauthenticated, ErrorReason.AuthenticationFailed, message);

    /// <summary>The credential's role is below what the call needs.</summary>
    /// <param name="required">The role the call needs.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException AccessDenied(CredentialRole required) =>
        Build(StatusCode.PermissionDenied, ErrorReason.AccessDenied, $"The call needs the {required.ToString().ToLowerInvariant()} role.", ("required", required.ToString().ToLowerInvariant()));

    /// <summary>The credential may not do this, for a reason other than its role.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException AccessDenied(string message) =>
        Build(StatusCode.PermissionDenied, ErrorReason.AccessDenied, message);

    /// <summary>No tenant with that id, or none named where one is needed, or one the credential is not bound to.</summary>
    /// <param name="tenant">The tenant as named, or empty when none was.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException TenantNotFound(string tenant) =>
        Build(StatusCode.NotFound, ErrorReason.TenantNotFound, tenant.Length == 0 ? "The call names no tenant, and its credential is not bound to one; send the nightingale-tenant header." : $"Tenant '{tenant}' was not found.", ("tenant", tenant));

    /// <summary>A credential of that name exists.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException CredentialExists(string name) =>
        Build(StatusCode.AlreadyExists, ErrorReason.CredentialExists, $"A credential named '{name}' exists.", ("name", name));

    /// <summary>No credential of that name among those the caller may manage.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException CredentialNotFound(string name) =>
        Build(StatusCode.NotFound, ErrorReason.CredentialNotFound, $"No credential named '{name}'.", ("name", name));

    /// <summary>A tenant of that name exists.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException TenantExists(string name) =>
        Build(StatusCode.AlreadyExists, ErrorReason.TenantExists, $"A tenant named '{name}' exists.", ("name", name));

    /// <summary>The tenant is disabled.</summary>
    /// <param name="tenantId">The tenant.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException TenantDisabled(Guid tenantId) =>
        Build(StatusCode.FailedPrecondition, ErrorReason.TenantDisabled, $"Tenant '{tenantId:D}' is disabled.", ("tenant", tenantId.ToString("D")));

    /// <summary>A part of the contract this server does not implement yet. Not a reason: the status code says it all.</summary>
    /// <param name="feature">What was asked for.</param>
    /// <returns>The exception to throw.</returns>
    public static RpcException NotImplemented(string feature) =>
        new(new global::Grpc.Core.Status(StatusCode.Unimplemented, $"{feature} is not implemented yet."));

    /// <summary>
    /// Turns a refusal the application core raised into the status the contract promises for it:
    /// a request that is not well formed, a role too low, credentials not accepted, a tenant
    /// missing or disabled, a persistent subscription missing, taken or run elsewhere, or
    /// something this server does not do yet. Not every exception is a
    /// status: one this does not know passes through, to be the internal error it is.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    /// <param name="status">The status to throw instead, when there is one.</param>
    /// <returns>True when the exception is a refusal the contract has a status for.</returns>
    public static bool TryTranslate(Exception exception, [NotNullWhen(true)] out RpcException? status)
    {
        status = exception switch
        {
            InvalidStreamNameException invalid => InvalidStreamName(invalid.Stream, invalid.Why),
            StreamOperationNotSupportedException refusal => StreamOperationNotSupported(refusal),

            // What the store refuses of a write. The two that are arguments are named before the
            // row for an argument, which would take them as nothing more.
            RevisionConflictException conflict => RevisionConflict(conflict),
            StreamConflictsException conflicts => StreamConflicts(conflicts),
            StreamDeletedException deleted => StreamDeleted(deleted.Stream),
            StreamNotFoundException missing => StreamNotFound(missing.Stream),
            AppendSizeExceededException exceeded => AppendSizeExceeded(exceeded.Stream, exceeded.Limit),
            DeletionDisabledException { Operation.Length: > 0 } disabled => DeletionDisabled(disabled.Stream, disabled.Operation, disabled.Allowed),
            ValueTooLongException { What: ValueTooLongException.StreamName, Stream: { Length: > 0 } stream } => InvalidStreamName(stream, "it is longer than the store holds"),

            // A null is nothing a caller sent: it is the server's own mistake, and is left to be
            // reported as one and not as the caller's argument.
            ArgumentNullException => null,
            ArgumentException argument => InvalidArgument(argument.Message),
            AccessDeniedException { Required: { } required } => AccessDenied(required),
            AccessDeniedException denied => AccessDenied(denied.Message),
            AuthenticationFailedException failed => AuthenticationFailed(failed.Message),
            TenantNotFoundException notFound => TenantNotFound(notFound.TenantId?.ToString("D") ?? string.Empty),
            TenantDisabledException disabled => TenantDisabled(disabled.TenantId),
            NotSupportedException unsupported => NotImplemented(unsupported.Message),
            OrdinalsNotEnabledException none => OrdinalsNotEnabled(none.Stream),
            OrdinalSequencerDisabledException => SequencerDisabled(),
            OrdinalSequencerFaultedException faulted => SequencerFaulted(faulted.Cause),

            PersistentSubscriptionExistsException { DifferingSettings.Count: > 0 } differs => PersistentSubscriptionExists(differs.Stream, differs.PersistentSubscription, differs.DifferingSettings),
            PersistentSubscriptionExistsException exists => PersistentSubscriptionExists(exists.Stream, exists.PersistentSubscription),
            PersistentSubscriptionNotFoundException missing => PersistentSubscriptionNotFound(missing.Stream, missing.PersistentSubscription),
            ParkedMessageNotFoundException { Position: { } position } parked => ParkedMessageNotFound(parked.Stream, parked.PersistentSubscription, position),

            ConsumerLimitReachedException { Limit: { } limit } full => ConsumerLimitReached(full.Stream, full.PersistentSubscription, limit),

            // What the managers of credentials and tenants refuse, each by the name it is about.
            CredentialExistsException exists => CredentialExists(exists.Name),
            CredentialNotFoundException missing => CredentialNotFound(missing.Name),
            TenantExistsException exists => TenantExists(exists.Name),

            // What a running persistent subscription ends its consumers with when its settings change under them.
            PersistentSubscriptionUpdatedException updated => PersistentSubscriptionUpdated(updated.Stream, updated.PersistentSubscription),

            // What a running persistent subscription ends its consumers with when it finds the lease gone, and what
            // is asked of one where it does not run.
            PersistentSubscriptionOwnedElsewhereException elsewhere => PersistentSubscriptionOwnedElsewhere(
                elsewhere.Stream,
                elsewhere.PersistentSubscription,
                elsewhere.Owner.Length == 0 ? null : new LeaseHolder(elsewhere.Owner, elsewhere.Address)),
            _ => null,
        };
        return status is not null;
    }

    private static string GetWireName(StreamOperation operation) => operation switch
    {
        StreamOperation.Append => "append",
        StreamOperation.Reset => "reset",
        StreamOperation.Archive => "archive",
        StreamOperation.Delete => "delete",
        StreamOperation.Metadata => "metadata",
        StreamOperation.Filter => "filter",
        StreamOperation.ReadByOrdinal => "read_by_ordinal",
        _ => "persistent_subscription",
    };

    private static RpcException Build(StatusCode code, ErrorReason reason, string message, params (string Key, string Value)[] metadata) =>
        Build(code, reason, message, [], metadata);

    /// <summary>The status with the reason and its metadata first, then any typed details a reason carries beside them.</summary>
    private static RpcException Build(StatusCode code, ErrorReason reason, string message, IMessage[] details, params (string Key, string Value)[] metadata)
    {
        var info = new ErrorInfo { Domain = ErrorReasons.Domain, Reason = ErrorReasons.GetName(reason) };
        foreach (var (key, value) in metadata)
        {
            info.Metadata[key] = value;
        }

        var status = new Status { Code = (int)code, Message = message, Details = { Any.Pack(info) } };
        foreach (var detail in details)
        {
            status.Details.Add(Any.Pack(detail));
        }

        return status.ToRpcException();
    }
}
