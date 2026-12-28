using Dracocephalum.Nightingale.Server.Grpc;
using Google.Rpc;
using Grpc.Core;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Grpc;

/// <summary>The translation of the shared exceptions into the statuses and reasons the contract promises.</summary>
public sealed class NightingaleErrorsTests
{
    [Fact]
    public void TryTranslate_WhenTheSequencerIsDisabledOrFaulted_ShouldGiveTheReasonAndStatusEachPromises()
    {
        // Act
        var disabled = NightingaleErrors.TryTranslate(new OrdinalSequencerDisabledException(), out var whenDisabled);
        var faulted = NightingaleErrors.TryTranslate(new OrdinalSequencerFaultedException("the batch timed out"), out var whenFaulted);

        // Assert
        disabled.ShouldBeTrue();
        whenDisabled!.StatusCode.ShouldBe(StatusCode.FailedPrecondition);
        whenDisabled.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason.ShouldBe("SEQUENCER_DISABLED");
        faulted.ShouldBeTrue();
        whenFaulted!.StatusCode.ShouldBe(StatusCode.Unavailable);
        whenFaulted.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["cause"].ShouldBe("the batch timed out");
    }

    [Fact]
    public void TryTranslate_WhenAPersistentSubscriptionRefuses_ShouldGiveTheReasonAndNameWhatTheRefusalNames()
    {
        // Arrange
        Exception[] refusals =
        [
            new PersistentSubscriptionExistsException("orders-1", "billing"),
            new PersistentSubscriptionNotFoundException("orders-1", "billing"),
            new PersistentSubscriptionUpdatedException("orders-1", "billing"),
            new ParkedMessageNotFoundException("orders-1", "billing", 9),
        ];

        // Act
        var statuses = refusals.Select(refusal => NightingaleErrors.TryTranslate(refusal, out var status) ? status : null).ToList();

        // Assert
        statuses.Select(status => status?.StatusCode).ShouldBe([StatusCode.AlreadyExists, StatusCode.NotFound, StatusCode.Aborted, StatusCode.NotFound]);
        statuses.Select(status => status?.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason).ShouldBe(["PERSISTENT_SUBSCRIPTION_EXISTS", "PERSISTENT_SUBSCRIPTION_NOT_FOUND", "PERSISTENT_SUBSCRIPTION_UPDATED", "PARKED_MESSAGE_NOT_FOUND"]);
        foreach (var info in statuses.Select(status => status!.GetRpcStatus()!.GetDetail<ErrorInfo>()))
        {
            info.Metadata["stream"].ShouldBe("orders-1");
            info.Metadata["persistent_subscription"].ShouldBe("billing");
        }

        statuses[3]!.GetRpcStatus()!.GetDetail<ErrorInfo>().Metadata["position"].ShouldBe("9");
    }

    [Fact]
    public void TryTranslate_WhenTheStoreHasNoOrdinals_ShouldGiveTheReasonAndNameTheStream()
    {
        // Act
        var translated = NightingaleErrors.TryTranslate(new OrdinalsNotEnabledException("$ce-orders"), out var status);

        // Assert
        translated.ShouldBeTrue();
        status!.StatusCode.ShouldBe(StatusCode.FailedPrecondition);
        status.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["stream"].ShouldBe("$ce-orders");
    }

    [Fact]
    public void TryTranslate_WhenAPersistentSubscriptionIsFull_ShouldGiveTheReasonAndTheLimit()
    {
        // Act
        var translated = NightingaleErrors.TryTranslate(new ConsumerLimitReachedException("orders-1", "billing", 2), out var status);
        var unknown = NightingaleErrors.TryTranslate(new ConsumerLimitReachedException("orders-1", "billing"), out _);

        // Assert
        translated.ShouldBeTrue();
        unknown.ShouldBeFalse();
        status!.StatusCode.ShouldBe(StatusCode.ResourceExhausted);
        var info = status.GetRpcStatus()!.GetDetail<ErrorInfo>();
        info.Reason.ShouldBe("CONSUMER_LIMIT_REACHED");
        info.Metadata["persistent_subscription"].ShouldBe("billing");
        info.Metadata["limit"].ShouldBe("2");
    }

    [Fact]
    public void RevisionConflict_ShouldSayTheActualRevisionOnlyWhenTheStreamExists()
    {
        // Act
        var found = NightingaleErrors.RevisionConflict(new RevisionConflictException("orders-1", StreamState.StreamRevision(3), 5));
        var missing = NightingaleErrors.RevisionConflict(new RevisionConflictException("orders-1", StreamState.StreamRevision(3), null));

        // Assert
        var whenFound = found.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        var whenMissing = missing.GetRpcStatus().ShouldNotBeNull().GetDetail<ErrorInfo>().ShouldNotBeNull();
        (whenFound.Metadata["stream"], whenFound.Metadata["expected"], whenFound.Metadata["actual"]).ShouldBe(("orders-1", "3", "5"));
        (whenMissing.Metadata["stream"], whenMissing.Metadata["expected"]).ShouldBe(("orders-1", "3"));
        whenMissing.Metadata.ContainsKey("actual").ShouldBeFalse();
    }

    [Fact]
    public void StreamConflicts_ShouldLeaveTheActualRevisionUnsetForAStreamThatDoesNotExist()
    {
        // Arrange
        var conflicts = new StreamConflictsException(
        [
            new StreamConflict(0, "orders-1", StreamState.StreamRevision(3), 5),
            new StreamConflict(1, "ledger-1", StreamState.StreamExists, null),
        ]);

        // Act
        var status = NightingaleErrors.StreamConflicts(conflicts);

        // Assert
        var said = status.GetRpcStatus().ShouldNotBeNull().GetDetail<Protocols.Grpc.V1.AppendConflicts>().ShouldNotBeNull().Conflicts;
        said.Select(conflict => (conflict.Index, conflict.Stream, conflict.HasActualRevision)).ShouldBe([(0, "orders-1", true), (1, "ledger-1", false)]);
        said[0].ActualRevision.ShouldBe(5);
    }

    [Fact]
    public void TryTranslate_WhenTheStoreRefusesAWrite_ShouldGiveTheReasonEachRefusalPromises()
    {
        // Act
        NightingaleErrors.TryTranslate(new RevisionConflictException("orders-1", StreamState.StreamRevision(3), 5), out var conflict).ShouldBeTrue();
        NightingaleErrors.TryTranslate(new StreamConflictsException([new StreamConflict(0, "orders-1", StreamState.NoStream, 2)]), out var conflicts).ShouldBeTrue();
        NightingaleErrors.TryTranslate(new StreamDeletedException("orders-1"), out var deleted).ShouldBeTrue();
        NightingaleErrors.TryTranslate(new StreamNotFoundException("orders-1"), out var missing).ShouldBeTrue();

        // Assert
        ReasonOf(conflict).ShouldBe("REVISION_CONFLICT");
        ReasonOf(conflicts).ShouldBe("STREAM_CONFLICTS");
        ReasonOf(deleted).ShouldBe("STREAM_DELETED");
        ReasonOf(missing).ShouldBe("STREAM_NOT_FOUND");
        deleted!.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["stream"].ShouldBe("orders-1");
        missing!.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["stream"].ShouldBe("orders-1");
    }

    [Fact]
    public void TryTranslate_WhenAnAppendIsTooLargeForTheStore_ShouldGiveTheStoresOwnLimitAndNotTakeItForAnArgument()
    {
        // Act: the refusal is an ArgumentException, which the table's row for an argument would take.
        var translated = NightingaleErrors.TryTranslate(new AppendSizeExceededException("orders-1", 100), out var status);

        // Assert
        translated.ShouldBeTrue();
        ReasonOf(status).ShouldBe("APPEND_SIZE_EXCEEDED");
        status!.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["limit"].ShouldBe("100");
    }

    [Fact]
    public void TryTranslate_WhenTheHostsDeletionLevelDoesNotReachAnOperation_ShouldSayWhichAndWhatIsAllowed()
    {
        // Act
        var translated = NightingaleErrors.TryTranslate(DeletionDisabledException.ForOperation("orders-1", "Delete", "Archive"), out var status);

        // Assert
        translated.ShouldBeTrue();
        status!.StatusCode.ShouldBe(StatusCode.PermissionDenied);
        ReasonOf(status).ShouldBe("DELETION_DISABLED");
        var metadata = status.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata;
        (metadata?["stream"], metadata?["operation"], metadata?["allowed"]).ShouldBe(("orders-1", "Delete", "Archive"));
    }

    [Fact]
    public void TryTranslate_WhenAStreamNameIsTooLong_ShouldRefuseTheNameWhereTheStoreSaysWhichAndTheArgumentWhereItDoesNot()
    {
        // Act
        NightingaleErrors.TryTranslate(new ValueTooLongException(ValueTooLongException.StreamName, "orders-1"), out var named).ShouldBeTrue();
        NightingaleErrors.TryTranslate(new ValueTooLongException(ValueTooLongException.StreamName), out var unnamed).ShouldBeTrue();
        NightingaleErrors.TryTranslate(new ValueTooLongException("event type", "orders-1"), out var type).ShouldBeTrue();

        // Assert
        ReasonOf(named).ShouldBe("INVALID_STREAM_NAME");
        named!.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["stream"].ShouldBe("orders-1");
        ReasonOf(unnamed).ShouldBe("INVALID_ARGUMENT");
        ReasonOf(type).ShouldBe("INVALID_ARGUMENT");
    }

    [Fact]
    public void TryTranslate_WhenTheServerItselfPassedANull_ShouldNotCallItTheCallersArgument()
    {
        // Act
        var translated = NightingaleErrors.TryTranslate(new ArgumentNullException("store"), out var status);

        // Assert
        translated.ShouldBeFalse();
        status.ShouldBeNull();
    }

    [Fact]
    public void TryTranslate_WhenACredentialOrATenantIsRefusedByName_ShouldGiveTheReasonAndTheName()
    {
        // Act
        NightingaleErrors.TryTranslate(CredentialExistsException.ForName("reader"), out var exists).ShouldBeTrue();
        NightingaleErrors.TryTranslate(CredentialNotFoundException.ForName("reader"), out var missing).ShouldBeTrue();
        NightingaleErrors.TryTranslate(TenantExistsException.ForName("billing"), out var taken).ShouldBeTrue();

        // Assert
        (ReasonOf(exists), exists!.StatusCode, exists.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["name"]).ShouldBe(("CREDENTIAL_EXISTS", StatusCode.AlreadyExists, "reader"));
        (ReasonOf(missing), missing!.StatusCode, missing.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["name"]).ShouldBe(("CREDENTIAL_NOT_FOUND", StatusCode.NotFound, "reader"));
        (ReasonOf(taken), taken!.StatusCode, taken.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Metadata["name"]).ShouldBe(("TENANT_EXISTS", StatusCode.AlreadyExists, "billing"));
    }

    private static string? ReasonOf(RpcException? status) => status?.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason;
}
