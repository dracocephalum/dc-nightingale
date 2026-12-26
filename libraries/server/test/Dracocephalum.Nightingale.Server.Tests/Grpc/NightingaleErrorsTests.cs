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
}
