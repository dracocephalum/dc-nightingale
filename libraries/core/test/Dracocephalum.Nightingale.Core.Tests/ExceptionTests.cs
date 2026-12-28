using Shouldly;

namespace Dracocephalum.Nightingale.Tests;

public sealed class ExceptionTests
{
    private const string Stream = "orders-1";

    private const string Name = "billing";

    private static readonly Guid Tenant = Guid.Parse("7d2b6c1e-0000-4000-8000-000000000001");

    /// <summary>Gets the exceptions that carry the three constructors every exception is expected to have.</summary>
    public static TheoryData<Type> Conventional => new()
    {
        typeof(AccessDeniedException),
        typeof(AppendSizeExceededException),
        typeof(AuthenticationFailedException),
        typeof(ConsumerLimitReachedException),
        typeof(CredentialExistsException),
        typeof(CredentialNotFoundException),
        typeof(DeletionDisabledException),
        typeof(PersistentSubscriptionExistsException),
        typeof(PersistentSubscriptionNotFoundException),
        typeof(PersistentSubscriptionUpdatedException),
        typeof(ParkedMessageNotFoundException),
        typeof(TenantDisabledException),
        typeof(TenantExistsException),
        typeof(TenantNotFoundException),
    };

    /// <summary>Gets the exceptions about one persistent subscription, which name its stream and the subscription.</summary>
    public static TheoryData<Type> OfAPersistentSubscription => new()
    {
        typeof(ConsumerLimitReachedException),
        typeof(PersistentSubscriptionExistsException),
        typeof(PersistentSubscriptionNotFoundException),
        typeof(PersistentSubscriptionUpdatedException),
        typeof(ParkedMessageNotFoundException),
    };

    /// <summary>Gets the exceptions about one stream, which take its name and nothing else.</summary>
    public static TheoryData<Type> OfAStream => new()
    {
        typeof(OrdinalsNotEnabledException),
        typeof(StreamDeletedException),
        typeof(StreamNotFoundException),
    };

    [Theory]
    [MemberData(nameof(Conventional))]
    public void Constructor_WhenGivenNothing_ShouldSayMoreThanItsBaseTypeDoes(Type type)
    {
        // Arrange
        var framework = Create(type.BaseType!);

        // Act
        var sut = Create(type);

        // Assert
        sut.Message.ShouldNotBeNullOrWhiteSpace();
        sut.Message.ShouldNotBe(framework.Message);
    }

    [Theory]
    [MemberData(nameof(Conventional))]
    public void Constructor_WhenGivenAMessage_ShouldCarryIt(Type type)
    {
        // Act
        var sut = Create(type, "The call was refused.");

        // Assert
        sut.Message.ShouldBe("The call was refused.");
        sut.InnerException.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Conventional))]
    public void Constructor_WhenGivenAMessageAndACause_ShouldCarryBoth(Type type)
    {
        // Arrange
        var cause = new TimeoutException();

        // Act
        var sut = Create(type, "The call was refused.", cause);

        // Assert
        sut.Message.ShouldBe("The call was refused.");
        sut.InnerException.ShouldBeSameAs(cause);
    }

    [Theory]
    [MemberData(nameof(OfAPersistentSubscription))]
    public void Constructor_WhenGivenAStreamAndAPersistentSubscription_ShouldNameBoth(Type type)
    {
        // Act
        var sut = Create(type, Stream, Name);

        // Assert
        ReadText(sut, "Stream").ShouldBe(Stream);
        ReadText(sut, "PersistentSubscription").ShouldBe(Name);
        sut.Message.ShouldContain("Stream 'orders-1', persistent subscription 'billing'.");
    }

    [Theory]
    [MemberData(nameof(OfAPersistentSubscription))]
    public void Constructor_WhenGivenOnlyAMessage_ShouldLeaveTheStreamAndThePersistentSubscriptionEmpty(Type type)
    {
        // Act
        var sut = Create(type, "The call was refused.");

        // Assert
        ReadText(sut, "Stream").ShouldBe(string.Empty);
        ReadText(sut, "PersistentSubscription").ShouldBe(string.Empty);
    }

    [Theory]
    [MemberData(nameof(OfAStream))]
    public void Constructor_WhenGivenAStream_ShouldNameIt(Type type)
    {
        // Act
        var sut = Create(type, Stream);

        // Assert
        ReadText(sut, "Stream").ShouldBe(Stream);
        sut.Message.ShouldContain("Stream 'orders-1'");
    }

    [Fact]
    public void AccessDenied_WhenGivenTheRoleRequired_ShouldCarryIt()
    {
        // Act
        var sut = new AccessDeniedException("Only an operator may do this.", CredentialRole.Ops);

        // Assert
        sut.Required.ShouldBe(CredentialRole.Ops);
        sut.Message.ShouldBe("Only an operator may do this.");
    }

    [Fact]
    public void AccessDenied_WhenGivenNoRole_ShouldRequireNone()
    {
        // Act
        var sut = new AccessDeniedException("The credential may not do this.");

        // Assert
        sut.Required.ShouldBeNull();
    }

    [Fact]
    public void AppendSizeExceeded_WhenTheLimitIsKnown_ShouldNameTheStreamAndTheLimit()
    {
        // Act
        var sut = new AppendSizeExceededException(Stream, 500);

        // Assert
        sut.Stream.ShouldBe(Stream);
        sut.Limit.ShouldBe(500);
        sut.Message.ShouldContain("stream 'orders-1'");
        sut.Message.ShouldContain("than the 500 one append may");
    }

    [Fact]
    public void AppendSizeExceeded_WhenTheLimitIsUnknown_ShouldLeaveItOutOfTheMessage()
    {
        // Act
        var sut = new AppendSizeExceededException(Stream, 0);

        // Assert
        sut.Limit.ShouldBe(0);
        sut.Message.ShouldContain("stream 'orders-1'");
        sut.Message.ShouldContain("than one append may");
    }

    [Fact]
    public void AppendSizeExceeded_WhenGivenACause_ShouldCarryIt()
    {
        // Arrange
        var cause = new TimeoutException();

        // Act
        var sut = new AppendSizeExceededException(Stream, 500, cause);

        // Assert
        sut.InnerException.ShouldBeSameAs(cause);
    }

    [Fact]
    public void AppendSizeExceeded_WhenGivenOnlyAMessage_ShouldLeaveTheStreamEmpty()
    {
        // Act
        var sut = new AppendSizeExceededException("The append is too large.");

        // Assert
        sut.Stream.ShouldBe(string.Empty);
        sut.Limit.ShouldBe(0);
    }

    [Fact]
    public void PersistentSubscriptionOwnedElsewhere_WhenTheOwnerAdvertisesAnAddress_ShouldNameTheOwnerAndTheAddress()
    {
        // Arrange
        var address = new Uri("http://node-2.example:2113");

        // Act
        var sut = new PersistentSubscriptionOwnedElsewhereException(Stream, Name, "node-2", address);

        // Assert
        sut.Stream.ShouldBe(Stream);
        sut.PersistentSubscription.ShouldBe(Name);
        sut.Owner.ShouldBe("node-2");
        sut.Address.ShouldBe(address);
        sut.Message.ShouldBe("Persistent subscription 'billing' on stream 'orders-1' is owned by instance node-2 at http://node-2.example:2113/.");
    }

    [Fact]
    public void PersistentSubscriptionOwnedElsewhere_WhenTheOwnerAdvertisesNoAddress_ShouldSaySo()
    {
        // Act
        var sut = new PersistentSubscriptionOwnedElsewhereException(Stream, Name, "node-2");

        // Assert
        sut.Owner.ShouldBe("node-2");
        sut.Address.ShouldBeNull();
        sut.Message.ShouldBe("Persistent subscription 'billing' on stream 'orders-1' is owned by instance node-2, which advertises no address.");
    }

    [Fact]
    public void PersistentSubscriptionOwnedElsewhere_WhenNoInstanceHoldsThePersistentSubscription_ShouldNameNoOwner()
    {
        // Act
        var sut = new PersistentSubscriptionOwnedElsewhereException(Stream, Name);

        // Assert
        sut.Stream.ShouldBe(Stream);
        sut.PersistentSubscription.ShouldBe(Name);
        sut.Owner.ShouldBe(string.Empty);
        sut.Address.ShouldBeNull();
        sut.Message.ShouldContain("Persistent subscription 'billing' on stream 'orders-1' is no longer owned by this instance");
    }

    [Fact]
    public void OrdinalSequencerDisabled_WhenRaised_ShouldSayTheSequencerIsDisabled()
    {
        // Act
        OrdinalSequencerException sut = new OrdinalSequencerDisabledException();

        // Assert
        sut.Message.ShouldStartWith("The ordinal sequencer is disabled");
        sut.InnerException.ShouldBeNull();
    }

    [Fact]
    public void OrdinalSequencerFaulted_WhenGivenWhatWentWrong_ShouldCarryItInTheCauseAndTheMessage()
    {
        // Arrange
        var failure = new TimeoutException();

        // Act
        OrdinalSequencerException sut = new OrdinalSequencerFaultedException("the connection was lost", failure);

        // Assert
        sut.ShouldBeOfType<OrdinalSequencerFaultedException>().Cause.ShouldBe("the connection was lost");
        sut.Message.ShouldEndWith("trying again: the connection was lost");
        sut.InnerException.ShouldBeSameAs(failure);
    }

    [Fact]
    public void RevisionConflict_WhenRaised_ShouldCarryWhatWasExpectedAndWhatWasFound()
    {
        // Act
        var sut = new RevisionConflictException(Stream, StreamState.NoStream, 4);

        // Assert
        sut.Stream.ShouldBe(Stream);
        sut.ExpectedState.ShouldBe(StreamState.NoStream);
        sut.ActualRevision.ShouldBe(4);
        sut.Message.ShouldBe("Stream 'orders-1' was expected at NoStream but is at revision 4.");
    }

    [Fact]
    public void RevisionConflict_WhenTheStreamDoesNotExist_ShouldCarryNoRevisionAndSaySo()
    {
        // Act
        var sut = new RevisionConflictException(Stream, StreamState.StreamRevision(3), null);

        // Assert
        sut.ActualRevision.ShouldBeNull();
        sut.Message.ShouldBe("Stream 'orders-1' was expected at 3 but does not exist.");
    }

    [Fact]
    public void TenantDisabled_WhenGivenTheTenant_ShouldNameIt()
    {
        // Act
        var sut = new TenantDisabledException(Tenant);

        // Assert
        sut.TenantId.ShouldBe(Tenant);
        sut.Message.ShouldBe("Tenant '7d2b6c1e-0000-4000-8000-000000000001' is disabled.");
    }

    [Fact]
    public void TenantNotFound_WhenGivenTheTenant_ShouldNameIt()
    {
        // Act
        var sut = new TenantNotFoundException(Tenant);

        // Assert
        sut.TenantId.ShouldBe(Tenant);
        sut.Message.ShouldBe("Tenant '7d2b6c1e-0000-4000-8000-000000000001' was not found.");
    }

    [Fact]
    public void TenantNotFound_WhenTheCallNamedNoTenant_ShouldSaySo()
    {
        // Act
        var sut = new TenantNotFoundException((Guid?)null);

        // Assert
        sut.TenantId.ShouldBeNull();
        sut.Message.ShouldStartWith("The call named no tenant");
    }

    [Fact]
    public void ValueTooLong_WhenGivenWhatWasTooLong_ShouldNameIt()
    {
        // Arrange
        var cause = new TimeoutException();

        // Act
        var sut = new ValueTooLongException(ValueTooLongException.StreamName, cause);

        // Assert
        sut.What.ShouldBe("stream name");
        sut.Message.ShouldBe("The stream name is longer than the store holds.");
        sut.InnerException.ShouldBeSameAs(cause);
    }

    [Fact]
    public void ParkedMessageNotFound_WhenGivenThePosition_ShouldCarryItAndSayIt()
    {
        // Act
        var known = new ParkedMessageNotFoundException(Stream, Name, 9);
        var unknown = new ParkedMessageNotFoundException(Stream, Name);

        // Assert
        known.Position.ShouldBe(9);
        known.Message.ShouldContain("position 9");
        known.Stream.ShouldBe(Stream);
        known.PersistentSubscription.ShouldBe(Name);
        unknown.Position.ShouldBeNull();
    }

    [Fact]
    public void ConsumerLimitReached_WhenGivenTheLimit_ShouldCarryItAndSayIt()
    {
        // Act
        var known = new ConsumerLimitReachedException(Stream, Name, 2);
        var unknown = new ConsumerLimitReachedException(Stream, Name);

        // Assert
        known.Limit.ShouldBe(2);
        known.Message.ShouldContain("the 2 consumer(s)");
        known.Stream.ShouldBe(Stream);
        known.PersistentSubscription.ShouldBe(Name);
        unknown.Limit.ShouldBeNull();
    }

    [Fact]
    public void PersistentSubscriptionExistsException_ForOtherSettings_ShouldNameThemAndSayNothingWasChanged()
    {
        // Act
        var sut = new PersistentSubscriptionExistsException("orders-1", "billing", ["MaxRetryCount", "BufferSize"]);

        // Assert
        (sut.Stream, sut.PersistentSubscription).ShouldBe(("orders-1", "billing"));
        sut.DifferingSettings.ShouldBe(["MaxRetryCount", "BufferSize"]);
        sut.Message.ShouldContain("MaxRetryCount, BufferSize");
        sut.Message.ShouldContain("not changed");
    }

    [Fact]
    public void PersistentSubscriptionExistsException_ForAPlainCreate_ShouldNameNoSettings()
    {
        // Act
        var sut = new PersistentSubscriptionExistsException("orders-1", "billing");

        // Assert
        sut.DifferingSettings.ShouldBeEmpty();
    }

    [Fact]
    public void ValueTooLongException_ForAStreamName_ShouldCarryTheNameThatWasTooLong()
    {
        // Act
        var named = new ValueTooLongException(ValueTooLongException.StreamName, "orders-1");
        var unnamed = new ValueTooLongException("event type");

        // Assert
        (named.What, named.Stream).ShouldBe((ValueTooLongException.StreamName, "orders-1"));
        unnamed.Stream.ShouldBeEmpty();
    }

    [Fact]
    public void ForOperation_ShouldSayTheOperationAndTheHostsLevelAndKeepThem()
    {
        // Act
        var said = DeletionDisabledException.ForOperation("orders-1", "Delete", "Archive");
        var given = DeletionDisabledException.ForOperation("orders-1", "Delete", "Archive", "As the server said it.");
        var plain = new DeletionDisabledException("Refused.");

        // Assert
        said.Message.ShouldBe("Delete is disabled on this server: Nightingale:Deletion:Allowed is Archive, and Delete needs Delete or above.");
        (said.Stream, said.Operation, said.Allowed).ShouldBe(("orders-1", "Delete", "Archive"));
        given.Message.ShouldBe("As the server said it.");
        (plain.Stream, plain.Operation, plain.Allowed).ShouldBe((string.Empty, string.Empty, string.Empty));
    }

    [Fact]
    public void ForName_ShouldSayTheNameInTheMessageAndKeepIt()
    {
        // Arrange
        var cause = new InvalidOperationException("The database refused the row.");

        // Act
        var exists = CredentialExistsException.ForName("reader", cause);
        var missing = CredentialNotFoundException.ForName("reader");
        var taken = TenantExistsException.ForName("billing");

        // Assert
        (exists.Name, exists.Message, exists.InnerException).ShouldBe(("reader", "A credential named 'reader' exists.", cause));
        (missing.Name, missing.Message).ShouldBe(("reader", "No credential named 'reader'."));
        (taken.Name, taken.Message).ShouldBe(("billing", "A tenant named 'billing' exists."));
    }

    [Fact]
    public void Name_WhenTheExceptionWasMadeFromAMessage_ShouldBeEmpty()
    {
        // Act & Assert
        new CredentialExistsException("It exists.").Name.ShouldBeEmpty();
        new CredentialNotFoundException().Name.ShouldBeEmpty();
        new TenantExistsException("It exists.", new InvalidOperationException()).Name.ShouldBeEmpty();
    }

    private static Exception Create(Type type, params object[] arguments) =>
        (Exception)Activator.CreateInstance(type, arguments)!;

    private static string? ReadText(Exception sut, string property) =>
        (string?)sut.GetType().GetProperty(property)?.GetValue(sut);
}
