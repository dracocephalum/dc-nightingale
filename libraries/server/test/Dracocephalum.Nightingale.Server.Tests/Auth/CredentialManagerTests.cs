using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using FakeItEasy;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Auth;

/// <summary>
/// The rules of managing credentials, against a fake table and with no transport in sight: who
/// may make what, what a bound admin sees, and the one call any role may make.
/// </summary>
public sealed class CredentialManagerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Billing = Guid.NewGuid();
    private static readonly Guid Shipping = Guid.NewGuid();
    private static readonly NightingalePrincipal GlobalAdmin = new("admin", CredentialRole.Admin, null, "Basic");
    private static readonly NightingalePrincipal BillingAdmin = new("billing-admin", CredentialRole.Admin, Billing, "Basic");

    private readonly ICredentialRepository _credentials = A.Fake<ICredentialRepository>();
    private readonly PasswordHasher _hasher = new(new NightingaleOptionsBase.AuthSettings { Iterations = 10_000 });

    public CredentialManagerTests()
    {
        A.CallTo(() => _credentials.FindAsync(A<string>._, A<CancellationToken>._)).Returns((Credential?)null);
        A.CallTo(() => _credentials.UpdateAsync(A<Guid>._, A<CredentialRole?>._, A<Guid?>._, A<bool?>._, A<string?>._, A<CancellationToken>._))
            .ReturnsLazily((Guid id, CredentialRole? _, Guid? _, bool? _, string? _, CancellationToken _) => new Credential { Id = id, Name = "updated", PasswordHash = string.Empty });
    }

    /// <summary>The manager as one call has it: made for the call, whose caller it is asked about.</summary>
    private CredentialManager As(NightingalePrincipal caller)
    {
        var call = new CallContext(new Authorizer());
        call.Open(caller, TenantSelection.None);
        return new CredentialManager(_credentials, _hasher, new TestOptions(), new FakeTimeProvider(Now), call);
    }

    [Fact]
    public async Task CreateAsync_ShouldHashThePasswordAndStampTheRow()
    {
        // Arrange
        Credential? written = null;
        A.CallTo(() => _credentials.CreateAsync(A<Credential>._, A<CancellationToken>._)).Invokes((Credential row, CancellationToken _) => written = row);

        // Act
        var made = await As(GlobalAdmin).CreateAsync(new NewCredential("operator", "operator-password-12", CredentialRole.Ops, Billing), TestContext.Current.CancellationToken);

        // Assert
        written.ShouldBeSameAs(made);
        made.Name.ShouldBe("operator");
        made.Role.ShouldBe(CredentialRole.Ops);
        made.TenantId.ShouldBe(Billing);
        made.CreatedAt.ShouldBe(Now);
        made.PasswordChangedAt.ShouldBe(Now);
        _hasher.Verify("operator-password-12", made.PasswordHash).Matches.ShouldBeTrue();
    }

    [Fact]
    public async Task CreateAsync_ShouldKeepTheRoleAndTenantWithinTheCallers()
    {
        // Act
        var notAdmin = await Should.ThrowAsync<AccessDeniedException>(async () => await As(new NightingalePrincipal("ops", CredentialRole.Ops, null, "Basic")).CreateAsync(new NewCredential("x", "x-password-12345", CredentialRole.User, null), TestContext.Current.CancellationToken));
        var otherTenant = await Should.ThrowAsync<AccessDeniedException>(async () => await As(BillingAdmin).CreateAsync(new NewCredential("x", "x-password-12345", CredentialRole.User, Shipping), TestContext.Current.CancellationToken));
        var global = await Should.ThrowAsync<AccessDeniedException>(async () => await As(BillingAdmin).CreateAsync(new NewCredential("x", "x-password-12345", CredentialRole.User, null), TestContext.Current.CancellationToken));
        var ownTenantAdmin = await As(BillingAdmin).CreateAsync(new NewCredential("billing-admin-2", "x-password-12345", CredentialRole.Admin, Billing), TestContext.Current.CancellationToken);

        // Assert
        notAdmin.Required.ShouldBe(CredentialRole.Admin);
        otherTenant.Message.ShouldContain("its own tenant");
        global.Message.ShouldContain("its own tenant");
        ownTenantAdmin.TenantId.ShouldBe(Billing);
        A.CallTo(() => _credentials.CreateAsync(ownTenantAdmin, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CreateAsync_WithABadNameOrPassword_ShouldSayWhatIsWrong()
    {
        // Act
        var admin = await Should.ThrowAsync<ArgumentException>(async () => await As(GlobalAdmin).CreateAsync(new NewCredential("Admin", "x-password-12345", CredentialRole.User, null), TestContext.Current.CancellationToken));
        var colon = await Should.ThrowAsync<ArgumentException>(async () => await As(GlobalAdmin).CreateAsync(new NewCredential("a:b", "x-password-12345", CredentialRole.User, null), TestContext.Current.CancellationToken));
        var shortPassword = await Should.ThrowAsync<ArgumentException>(async () => await As(GlobalAdmin).CreateAsync(new NewCredential("reader", "short", CredentialRole.User, null), TestContext.Current.CancellationToken));

        // Assert
        admin.Message.ShouldContain("built-in administrator");
        colon.Message.ShouldContain("':'");
        shortPassword.Message.ShouldContain("at least 12 characters");
    }

    [Fact]
    public async Task UpdateAsync_ForABoundAdmin_ShouldNotFindAnotherTenantsCredentialAndShouldMakeGlobalThroughTheStore()
    {
        // Arrange
        A.CallTo(() => _credentials.FindAsync("shipping-reader", A<CancellationToken>._)).Returns(new Credential { Id = Guid.NewGuid(), Name = "shipping-reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Shipping });
        var own = new Credential { Id = Guid.NewGuid(), Name = "billing-reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Billing };
        A.CallTo(() => _credentials.FindAsync("billing-reader", A<CancellationToken>._)).Returns(own);

        // Act
        var hidden = await Should.ThrowAsync<CredentialNotFoundException>(async () => await As(BillingAdmin).UpdateAsync("shipping-reader", new CredentialChanges(Disabled: true), TestContext.Current.CancellationToken));
        var unbinding = await Should.ThrowAsync<AccessDeniedException>(async () => await As(BillingAdmin).UpdateAsync("billing-reader", new CredentialChanges(Tenant: TenantBinding.Global), TestContext.Current.CancellationToken));
        await As(GlobalAdmin).UpdateAsync("billing-reader", new CredentialChanges(CredentialRole.Ops, TenantBinding.Global, Disabled: false), TestContext.Current.CancellationToken);

        // Assert
        hidden.Message.ShouldContain("shipping-reader");
        unbinding.Message.ShouldContain("its own tenant");
        A.CallTo(() => _credentials.UpdateAsync(own.Id, CredentialRole.Ops, Guid.Empty, false, null, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ChangeOwnPasswordAsync_ShouldRefuseTheAdministratorAndAWrongCurrentPassword()
    {
        // Arrange
        var reader = new Credential { Id = Guid.NewGuid(), Name = "reader", PasswordHash = _hasher.Hash("reader-password-12"), Role = CredentialRole.User, TenantId = Billing };
        A.CallTo(() => _credentials.FindAsync("reader", A<CancellationToken>._)).Returns(reader);
        string? stored = null;
        A.CallTo(() => _credentials.UpdateAsync(reader.Id, null, null, null, A<string?>._, A<CancellationToken>._))
            .Invokes((Guid _, CredentialRole? _, Guid? _, bool? _, string? hash, CancellationToken _) => stored = hash);

        // Act
        var administrator = await Should.ThrowAsync<AccessDeniedException>(async () => await As(NightingalePrincipal.Anonymous).ChangeOwnPasswordAsync("x", "y-password-123456", TestContext.Current.CancellationToken));
        var wrong = await Should.ThrowAsync<AuthenticationFailedException>(async () => await As(new NightingalePrincipal("reader", CredentialRole.User, Billing, "Basic")).ChangeOwnPasswordAsync("reader-password-13", "reader-password-14", TestContext.Current.CancellationToken));
        await As(new NightingalePrincipal("reader", CredentialRole.User, Billing, "Basic")).ChangeOwnPasswordAsync("reader-password-12", "reader-password-14", TestContext.Current.CancellationToken);

        // Assert
        administrator.Message.ShouldContain("configuration");
        wrong.Message.ShouldContain("current password");
        stored.ShouldNotBeNull();
        _hasher.Verify("reader-password-14", stored).Matches.ShouldBeTrue();
    }

    [Fact]
    public async Task SetPasswordAsync_ShouldStoreTheHashOfTheNewPasswordAndNothingElse()
    {
        // Arrange
        var reader = new Credential { Id = Guid.NewGuid(), Name = "reader", PasswordHash = _hasher.Hash("reader-password-12"), Role = CredentialRole.User, TenantId = Billing };
        A.CallTo(() => _credentials.FindAsync("reader", A<CancellationToken>._)).Returns(reader);
        string? stored = null;
        A.CallTo(() => _credentials.UpdateAsync(reader.Id, null, null, null, A<string?>._, A<CancellationToken>._))
            .Invokes((Guid _, CredentialRole? _, Guid? _, bool? _, string? hash, CancellationToken _) => stored = hash)
            .Returns(reader);

        // Act
        var updated = await As(BillingAdmin).SetPasswordAsync("reader", "reader-password-14", TestContext.Current.CancellationToken);

        // Assert
        updated.ShouldBeSameAs(reader);
        _hasher.Verify("reader-password-14", stored.ShouldNotBeNull()).Matches.ShouldBeTrue();
    }

    [Fact]
    public async Task SetPasswordAsync_WhenItCannotBeDone_ShouldSayWhyAndStoreNothing()
    {
        // Arrange: a credential of another tenant, and one of the caller's own.
        A.CallTo(() => _credentials.FindAsync("shipping-reader", A<CancellationToken>._)).Returns(new Credential { Id = Guid.NewGuid(), Name = "shipping-reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Shipping });
        A.CallTo(() => _credentials.FindAsync("billing-reader", A<CancellationToken>._)).Returns(new Credential { Id = Guid.NewGuid(), Name = "billing-reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Billing });
        var user = new NightingalePrincipal("billing-reader", CredentialRole.User, Billing, "Basic");

        // Act
        var notAnAdmin = await Should.ThrowAsync<AccessDeniedException>(async () => await As(user).SetPasswordAsync("billing-reader", "reader-password-14", TestContext.Current.CancellationToken));
        var hidden = await Should.ThrowAsync<CredentialNotFoundException>(async () => await As(BillingAdmin).SetPasswordAsync("shipping-reader", "reader-password-14", TestContext.Current.CancellationToken));
        var tooShort = await Should.ThrowAsync<ArgumentException>(async () => await As(BillingAdmin).SetPasswordAsync("billing-reader", "short", TestContext.Current.CancellationToken));

        // Assert
        notAnAdmin.ShouldNotBeNull();
        hidden.Message.ShouldContain("shipping-reader");
        tooShort.Message.ShouldContain("password");
        A.CallTo(() => _credentials.UpdateAsync(A<Guid>._, A<CredentialRole?>._, A<Guid?>._, A<bool?>._, A<string?>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task SetPasswordAsync_WhenTheCredentialIsDeletedMeanwhile_ShouldSayItIsNotThere()
    {
        // Arrange: found, and gone when the store is asked to change it.
        var reader = new Credential { Id = Guid.NewGuid(), Name = "reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Billing };
        A.CallTo(() => _credentials.FindAsync("reader", A<CancellationToken>._)).Returns(reader);
        A.CallTo(() => _credentials.UpdateAsync(reader.Id, null, null, null, A<string?>._, A<CancellationToken>._)).Returns((Credential?)null);

        // Act
        var gone = await Should.ThrowAsync<CredentialNotFoundException>(async () => await As(GlobalAdmin).SetPasswordAsync("reader", "reader-password-14", TestContext.Current.CancellationToken));

        // Assert
        gone.Message.ShouldContain("reader");
    }

    [Fact]
    public async Task DeleteAsync_ShouldDeleteWhatTheCallerManagesAndSayWhenItIsNotThere()
    {
        // Arrange: one credential the store deletes, one it no longer finds when asked to, and one of another tenant.
        var reader = new Credential { Id = Guid.NewGuid(), Name = "reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Billing };
        var vanished = new Credential { Id = Guid.NewGuid(), Name = "vanished", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Billing };
        var other = new Credential { Id = Guid.NewGuid(), Name = "shipping-reader", PasswordHash = string.Empty, Role = CredentialRole.User, TenantId = Shipping };
        A.CallTo(() => _credentials.FindAsync("reader", A<CancellationToken>._)).Returns(reader);
        A.CallTo(() => _credentials.FindAsync("vanished", A<CancellationToken>._)).Returns(vanished);
        A.CallTo(() => _credentials.FindAsync("shipping-reader", A<CancellationToken>._)).Returns(other);
        A.CallTo(() => _credentials.DeleteAsync(reader.Id, A<CancellationToken>._)).Returns(true);
        A.CallTo(() => _credentials.DeleteAsync(vanished.Id, A<CancellationToken>._)).Returns(false);

        // Act
        await As(BillingAdmin).DeleteAsync("reader", TestContext.Current.CancellationToken);
        var gone = await Should.ThrowAsync<CredentialNotFoundException>(async () => await As(BillingAdmin).DeleteAsync("vanished", TestContext.Current.CancellationToken));
        var hidden = await Should.ThrowAsync<CredentialNotFoundException>(async () => await As(BillingAdmin).DeleteAsync("shipping-reader", TestContext.Current.CancellationToken));

        // Assert
        A.CallTo(() => _credentials.DeleteAsync(reader.Id, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        gone.Message.ShouldContain("vanished");
        hidden.Message.ShouldContain("shipping-reader");
        A.CallTo(() => _credentials.DeleteAsync(other.Id, A<CancellationToken>._)).MustNotHaveHappened();
    }

    private sealed class TestOptions : NightingaleOptionsBase
    {
    }
}
