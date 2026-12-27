using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using Dracocephalum.Nightingale.Server.Subscriptions;
using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Auth;

/// <summary>
/// The rules of managing tenants, against a fake table and a fake provisioner: a global admin's
/// call, every one of them; the store readied before a new tenant's row, the next store id taken
/// when another create took it first, and a change known to this instance at once.
/// </summary>
public sealed class TenantManagerTests
{
    private static readonly NightingalePrincipal GlobalAdmin = new("admin", CredentialRole.Admin, null, "Basic");

    private readonly ITenantRepository _tenants = A.Fake<ITenantRepository>();
    private readonly ITenantProvisioner _provisioner = A.Fake<ITenantProvisioner>();
    private readonly TenantDirectory _directory = new(new InMemoryContexts(), new PersistentSubscriptionRegistry(), NullLogger<TenantDirectory>.Instance);

    public TenantManagerTests()
    {
        A.CallTo(() => _tenants.FindByNameAsync(A<string>._, A<CancellationToken>._)).Returns((Tenant?)null);
        A.CallTo(() => _tenants.GetNextStoreTenantIdAsync(A<CancellationToken>._)).Returns("2");
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._))
            .ReturnsLazily((string name, string storeTenantId, CancellationToken _) => Row(name, storeTenantId));
    }

    /// <summary>The manager as one call has it: made for the call, whose caller it is asked about.</summary>
    private TenantManager As(NightingalePrincipal caller)
    {
        var call = new CallContext(new Authorizer());
        call.Open(caller, TenantSelection.None);
        return new TenantManager(_tenants, _provisioner, _directory, call);
    }

    [Fact]
    public async Task CreateAsync_ShouldNeedAGlobalAdmin()
    {
        // Act
        var made = await As(GlobalAdmin).CreateAsync("acme", TestContext.Current.CancellationToken);
        var ops = await Should.ThrowAsync<AccessDeniedException>(async () => await As(new NightingalePrincipal("ops", CredentialRole.Ops, null, "Basic")).CreateAsync("x", TestContext.Current.CancellationToken));
        var bound = await Should.ThrowAsync<AccessDeniedException>(async () => await As(new NightingalePrincipal("billing-admin", CredentialRole.Admin, Guid.NewGuid(), "Basic")).CreateAsync("x", TestContext.Current.CancellationToken));

        // Assert
        made.Name.ShouldBe("acme");
        ops.Required.ShouldBe(CredentialRole.Admin);
        bound.Message.ShouldContain("global administrator");
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CreateAsync_ShouldReadyTheStoreForTheNextStoreIdBeforeAddingTheRow()
    {
        // Act
        var made = await As(GlobalAdmin).CreateAsync("acme", TestContext.Current.CancellationToken);

        // Assert
        made.StoreTenantId.ShouldBe("2");
        A.CallTo(() => _provisioner.ProvisionAsync("2", A<CancellationToken>._)).MustHaveHappenedOnceExactly()
            .Then(A.CallTo(() => _tenants.TryAddAsync("acme", "2", A<CancellationToken>._)).MustHaveHappenedOnceExactly());
    }

    [Fact]
    public async Task CreateAsync_WhenTheNameIsTaken_ShouldThrowThatItExistsAndReadyNothing()
    {
        // Arrange
        A.CallTo(() => _tenants.FindByNameAsync("billing", A<CancellationToken>._)).Returns(Row("billing", "7"));

        // Act
        var exists = await Should.ThrowAsync<TenantExistsException>(async () => await As(GlobalAdmin).CreateAsync("billing", TestContext.Current.CancellationToken));

        // Assert
        exists.Message.ShouldContain("billing");
        A.CallTo(_provisioner).MustNotHaveHappened();
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenNoTenantHasTheName_ShouldMakeItAndSaySo()
    {
        // Act
        var (tenant, created) = await As(GlobalAdmin).CreateIfNotExistsAsync("acme", TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeTrue();
        (tenant.Name, tenant.StoreTenantId).ShouldBe(("acme", "2"));
        A.CallTo(() => _provisioner.ProvisionAsync("2", A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateIfNotExistsAsync_WhenATenantHasTheName_ShouldGiveItAsItIsAndReadyNothing(bool disabled)
    {
        // Arrange: a tenant someone disabled stays disabled; the call changes nothing.
        var existing = Row("billing", "7");
        existing.IsDisabled = disabled;
        A.CallTo(() => _tenants.FindByNameAsync("billing", A<CancellationToken>._)).Returns(existing);

        // Act
        var (tenant, created) = await As(GlobalAdmin).CreateIfNotExistsAsync("billing", TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeFalse();
        tenant.ShouldBeSameAs(existing);
        tenant.IsDisabled.ShouldBe(disabled);
        A.CallTo(_provisioner).MustNotHaveHappened();
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
        A.CallTo(() => _tenants.UpdateAsync(A<Guid>._, A<string?>._, A<bool?>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_WhenAnotherCreateTookTheNameMeanwhile_ShouldGiveThatTenant()
    {
        // Arrange: free at first, refused at the row, and taken by the time it is looked for again.
        var theirs = Row("acme", "9");
        A.CallTo(() => _tenants.FindByNameAsync("acme", A<CancellationToken>._)).ReturnsNextFromSequence(null, theirs);
        A.CallTo(() => _tenants.TryAddAsync("acme", "2", A<CancellationToken>._)).Returns((Tenant?)null);

        // Act
        var (tenant, created) = await As(GlobalAdmin).CreateIfNotExistsAsync("acme", TestContext.Current.CancellationToken);

        // Assert
        created.ShouldBeFalse();
        tenant.ShouldBeSameAs(theirs);
    }

    [Fact]
    public async Task CreateIfNotExistsAsync_ShouldNeedAGlobalAdmin()
    {
        // Act & Assert
        await Should.ThrowAsync<AccessDeniedException>(async () => await As(new NightingalePrincipal("ops", CredentialRole.Ops, null, "Basic")).CreateIfNotExistsAsync("acme", TestContext.Current.CancellationToken));
        A.CallTo(() => _tenants.FindByNameAsync(A<string>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task CreateAsync_WhenAnotherCreateTookTheStoreIdFirst_ShouldReadyAndTakeTheNextOne()
    {
        // Arrange: the first row is refused, as when another instance added "2" meanwhile.
        A.CallTo(() => _tenants.GetNextStoreTenantIdAsync(A<CancellationToken>._)).ReturnsNextFromSequence("2", "3");
        A.CallTo(() => _tenants.TryAddAsync("acme", "2", A<CancellationToken>._)).Returns((Tenant?)null);

        // Act
        var made = await As(GlobalAdmin).CreateAsync("acme", TestContext.Current.CancellationToken);

        // Assert
        made.StoreTenantId.ShouldBe("3");
        A.CallTo(() => _provisioner.ProvisionAsync("2", A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _provisioner.ProvisionAsync("3", A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _tenants.FindByNameAsync("acme", A<CancellationToken>._)).MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task CreateAsync_WhenEveryAttemptIsRefused_ShouldFailSayingSo()
    {
        // Arrange
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._)).Returns((Tenant?)null);

        // Act
        var failed = await Should.ThrowAsync<InvalidOperationException>(async () => await As(GlobalAdmin).CreateAsync("acme", TestContext.Current.CancellationToken));

        // Assert
        failed.Message.ShouldContain("acme");
        A.CallTo(() => _tenants.TryAddAsync(A<string>._, A<string>._, A<CancellationToken>._)).MustHaveHappened(TenantManager.CreateAttempts, Times.Exactly);
    }

    [Fact]
    public async Task CreateAsync_ShouldMakeTheTenantKnownHereAtOnce()
    {
        // Act
        var made = await As(GlobalAdmin).CreateAsync("acme", TestContext.Current.CancellationToken);
        var known = await _directory.FindAsync(made.Id, TestContext.Current.CancellationToken);

        // Assert
        known.ShouldBe(new TenantDirectory.TenantEntry(made.Id, "2", false));
    }

    [Fact]
    public async Task UpdateAsync_WhenDisabled_ShouldSaySoHereAtOnce()
    {
        // Arrange
        var acme = Row("acme", "2");
        acme.IsDisabled = true;
        A.CallTo(() => _tenants.UpdateAsync(acme.Id, null, true, A<CancellationToken>._)).Returns(acme);

        // Act
        await As(GlobalAdmin).UpdateAsync(acme.Id, null, true, TestContext.Current.CancellationToken);
        var known = await _directory.FindAsync(acme.Id, TestContext.Current.CancellationToken);

        // Assert
        known.ShouldNotBeNull().IsDisabled.ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateAsync_WhenTheTenantIsUnknownOrTheNameIsBad_ShouldSaySo()
    {
        // Arrange
        var unknown = Guid.NewGuid();
        A.CallTo(() => _tenants.UpdateAsync(unknown, A<string?>._, A<bool?>._, A<CancellationToken>._)).Returns((Tenant?)null);

        // Act
        var notFound = await Should.ThrowAsync<TenantNotFoundException>(async () => await As(GlobalAdmin).UpdateAsync(unknown, null, true, TestContext.Current.CancellationToken));
        var blank = await Should.ThrowAsync<ArgumentException>(async () => await As(GlobalAdmin).UpdateAsync(unknown, " ", null, TestContext.Current.CancellationToken));

        // Assert
        notFound.TenantId.ShouldBe(unknown);
        blank.Message.ShouldContain("1 to 250");
    }

    private static Tenant Row(string name, string storeTenantId) => new() { Id = Guid.NewGuid(), Name = name, StoreTenantId = storeTenantId };
}
