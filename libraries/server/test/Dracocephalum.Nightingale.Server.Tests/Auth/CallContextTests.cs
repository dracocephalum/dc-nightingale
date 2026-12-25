using Dracocephalum.Nightingale.Server.Auth;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Auth;

public sealed class CallContextTests
{
    private static readonly NightingalePrincipal Operator = new("operator", CredentialRole.Ops, null, "Basic");

    [Fact]
    public void Principal_BeforeTheTransportOpenedTheContext_ShouldFailSayingSo()
    {
        // Arrange
        var sut = new CallContext(new Authorizer());

        // Act
        var failure = Should.Throw<InvalidOperationException>(() => sut.Principal);

        // Assert
        failure.Message.ShouldContain("not open");
    }

    [Fact]
    public async Task AuthorizeAsync_BeforeTheTransportOpenedTheContext_ShouldFailAndAllowNothing()
    {
        // Arrange
        var sut = new CallContext(new Authorizer());

        // Act & Assert
        await Should.ThrowAsync<InvalidOperationException>(async () => await sut.AuthorizeAsync(Permission.ReadEvents, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Open_ShouldKeepWhoTheCallIsFromTheTenantItNamedAndItsPeer()
    {
        // Arrange
        var sut = new CallContext(new Authorizer());
        var tenant = new TenantSelection(Guid.NewGuid(), false);

        // Act
        sut.Open(Operator, tenant, "ipv4:10.0.0.7:5000");

        // Assert
        sut.Principal.ShouldBeSameAs(Operator);
        sut.Tenant.ShouldBe(tenant);
        sut.Peer.ShouldBe("ipv4:10.0.0.7:5000");
    }

    [Fact]
    public void Open_ASecondTime_ShouldFailAndKeepTheFirstCaller()
    {
        // Arrange
        var sut = new CallContext(new Authorizer());
        sut.Open(Operator, TenantSelection.None);

        // Act
        var failure = Should.Throw<InvalidOperationException>(() => sut.Open(NightingalePrincipal.Anonymous, TenantSelection.None));

        // Assert
        failure.Message.ShouldContain("open already");
        sut.Principal.ShouldBeSameAs(Operator);
    }

    [Fact]
    public async Task AuthorizeAsync_ShouldAskForTheCallersRoleAndGiveTheTenantTheCallWorksIn()
    {
        // Arrange: a host that keeps no tenants, where the store's one tenant is every call's.
        var sut = new CallContext(new Authorizer());
        sut.Open(Operator, TenantSelection.None);

        // Act
        var scope = await sut.AuthorizeAsync(Permission.ManageStreams, TestContext.Current.CancellationToken);
        var refused = await Should.ThrowAsync<AccessDeniedException>(async () => await sut.AuthorizeAsync(Permission.ManageCredentials, TestContext.Current.CancellationToken));

        // Assert
        scope.ShouldBe(TenantScope.Default);
        refused.Required.ShouldBe(CredentialRole.Admin);
    }
}
