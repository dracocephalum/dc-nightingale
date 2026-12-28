using System.Globalization;

using Dracocephalum.Nightingale.Protocols.Grpc;
using Dracocephalum.Nightingale.Protocols.Grpc.V1;
using Google.Rpc;
using Grpc.Core;

namespace Dracocephalum.Nightingale.Client;

/// <summary>
/// Turns a failed call into the exception a caller can act on. The server promises one
/// <see cref="ErrorInfo"/> detail with a reason from the contract; the mapping keys on that reason
/// and never on the status code or the message. A failure without the detail, or with a reason
/// this build does not know, is surfaced as the raw <see cref="RpcException"/>.
/// </summary>
internal static class NightingaleErrorMapping
{
    /// <summary>Makes a unary call, with the server's failure as the exception the client documents.</summary>
    /// <typeparam name="T">What the call gives.</typeparam>
    /// <param name="call">The call.</param>
    /// <returns>What the call gave.</returns>
    public static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (RpcException exception)
        {
            throw ToException(exception);
        }
    }

    /// <summary>Maps a failed call.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>The exception to throw: a domain exception, an argument exception, or the original.</returns>
    public static Exception ToException(RpcException exception)
    {
        var status = exception.GetRpcStatus();
        var info = status?.GetDetail<ErrorInfo>();
        if (info is null || info.Domain != ErrorReasons.Domain)
        {
            return exception;
        }

        var stream = info.Metadata.TryGetValue("stream", out var name) ? name : string.Empty;
        return ErrorReasons.Parse(info.Reason) switch
        {
            ErrorReason.StreamConflicts when status!.GetDetail<AppendConflicts>() is { Conflicts.Count: > 0 } conflicts => new StreamConflictsException(
                conflicts.Conflicts.Select(conflict => new StreamConflict(conflict.Index, conflict.Stream, StreamState.FromInt64(conflict.ExpectedRevision), conflict.HasActualRevision ? conflict.ActualRevision : null)).ToList()),
            ErrorReason.RevisionConflict => new RevisionConflictException(
                stream,
                StreamState.FromInt64(info.GetNumber("expected", (long)ExpectedRevision.Any)),
                info.GetNumberOrNull("actual")),
            ErrorReason.StreamDeleted => new StreamDeletedException(stream),
            ErrorReason.StreamNotFound => new StreamNotFoundException(stream),
            ErrorReason.DeletionDisabled => info.GetText("operation") is { Length: > 0 } operation
                ? DeletionDisabledException.ForOperation(stream, operation, info.GetText("allowed"), exception.Status.Detail)
                : new DeletionDisabledException(exception.Status.Detail),
            ErrorReason.PersistentSubscriptionExists => info.GetText("differing_settings") is { Length: > 0 } differing
                ? new PersistentSubscriptionExistsException(stream, info.GetText("persistent_subscription"), differing.Split(','))
                : new PersistentSubscriptionExistsException(stream, info.GetText("persistent_subscription")),
            ErrorReason.PersistentSubscriptionNotFound => new PersistentSubscriptionNotFoundException(stream, info.GetText("persistent_subscription")),
            ErrorReason.PersistentSubscriptionOwnedElsewhere => new PersistentSubscriptionOwnedElsewhereException(stream, info.GetText("persistent_subscription"), info.GetText("owner"), info.GetAddress()),
            ErrorReason.ConsumerLimitReached => info.Metadata.ContainsKey("limit")
                ? new ConsumerLimitReachedException(stream, info.GetText("persistent_subscription"), (int)info.GetNumber("limit", 0))
                : new ConsumerLimitReachedException(stream, info.GetText("persistent_subscription")),
            ErrorReason.AppendSizeExceeded => new AppendSizeExceededException(stream, (int)info.GetNumber("limit", 0)),
            ErrorReason.PersistentSubscriptionUpdated => new PersistentSubscriptionUpdatedException(stream, info.GetText("persistent_subscription")),
            ErrorReason.ParkedMessageNotFound => info.GetNumberOrNull("position") is { } position && position >= 0
                ? new ParkedMessageNotFoundException(stream, info.GetText("persistent_subscription"), position)
                : new ParkedMessageNotFoundException(stream, info.GetText("persistent_subscription")),
            ErrorReason.OrdinalsNotEnabled => new OrdinalsNotEnabledException(stream),
            ErrorReason.SequencerDisabled => new OrdinalSequencerDisabledException(),
            ErrorReason.SequencerFaulted => new OrdinalSequencerFaultedException(info.GetText("cause")),
            ErrorReason.AuthenticationFailed => new AuthenticationFailedException(exception.Status.Detail),
            ErrorReason.AccessDenied => Enum.TryParse<CredentialRole>(info.GetText("required"), true, out var required) ? new AccessDeniedException(exception.Status.Detail, required) : new AccessDeniedException(exception.Status.Detail),
            ErrorReason.TenantNotFound => new TenantNotFoundException(Guid.TryParse(info.GetText("tenant"), out var missing) ? missing : null),
            ErrorReason.CredentialExists => info.GetText("name") is { Length: > 0 } existing ? CredentialExistsException.ForName(existing) : new CredentialExistsException(exception.Status.Detail),
            ErrorReason.CredentialNotFound => info.GetText("name") is { Length: > 0 } missing ? CredentialNotFoundException.ForName(missing) : new CredentialNotFoundException(exception.Status.Detail),
            ErrorReason.TenantExists => info.GetText("name") is { Length: > 0 } taken ? TenantExistsException.ForName(taken) : new TenantExistsException(exception.Status.Detail),
            ErrorReason.TenantDisabled => new TenantDisabledException(Guid.TryParse(info.GetText("tenant"), out var disabled) ? disabled : Guid.Empty),

            // What a stream of that name never takes, as a stream that cannot be written to says it.
            ErrorReason.StreamOperationNotSupported => new NotSupportedException(exception.Status.Detail),
            ErrorReason.InvalidStreamName or ErrorReason.InvalidArgument =>
                new ArgumentException(exception.Status.Detail),
            _ => exception,
        };
    }

    private static string GetText(this ErrorInfo info, string key) =>
        info.Metadata.TryGetValue(key, out var text) ? text : string.Empty;

    private static Uri? GetAddress(this ErrorInfo info) =>
        info.Metadata.TryGetValue("address", out var text) && Uri.TryCreate(text, UriKind.Absolute, out var address) ? address : null;

    private static long GetNumber(this ErrorInfo info, string key, long fallback) => info.GetNumberOrNull(key) ?? fallback;

    private static long? GetNumberOrNull(this ErrorInfo info, string key) =>
        info.Metadata.TryGetValue(key, out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
