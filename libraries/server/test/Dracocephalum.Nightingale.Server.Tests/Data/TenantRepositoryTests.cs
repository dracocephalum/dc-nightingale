using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Tests.Data;

/// <summary>The tenant repository over an in-memory table: the names taken, the store id a new tenant gets, the row it adds, what a rename or a disable does, and the listing.</summary>
public sealed class TenantRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryContexts _contexts = new();
    private readonly TenantRepository _sut;

    public TenantRepositoryTests()
    {
        _sut = new TenantRepository(_contexts, new FakeTimeProvider(Now));
    }

    [Fact]
    public async Task FindByNameAsync_ShouldGiveTheTenantThatHasTheNameOrNone()
    {
        // Arrange
        await _contexts.SeedAsync(new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" });

        // Act
        var taken = await _sut.FindByNameAsync("billing", TestContext.Current.CancellationToken);
        var free = await _sut.FindByNameAsync("shipping", TestContext.Current.CancellationToken);

        // Assert
        taken.ShouldNotBeNull().StoreTenantId.ShouldBe("1");
        free.ShouldBeNull();
    }

    [Fact]
    public async Task GetNextStoreTenantIdAsync_WhenThereIsNoTenant_ShouldGiveOne()
    {
        // Act
        var next = await _sut.GetNextStoreTenantIdAsync(TestContext.Current.CancellationToken);

        // Assert
        next.ShouldBe("1");
    }

    [Fact]
    public async Task GetNextStoreTenantIdAsync_ShouldGiveTheNumberAfterTheHighestInUsePassingOverIdsThatAreNotNumbers()
    {
        // Arrange: the default tenant's id is not a number, and counts as none.
        await _contexts.SeedAsync(
            new Tenant { Id = Tenant.DefaultId, Name = Tenant.DefaultName, StoreTenantId = Tenant.DefaultStoreTenantId },
            new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "7" },
            new Tenant { Id = Guid.NewGuid(), Name = "shipping", StoreTenantId = "3" });

        // Act
        var next = await _sut.GetNextStoreTenantIdAsync(TestContext.Current.CancellationToken);

        // Assert
        next.ShouldBe("8");
    }

    [Fact]
    public async Task TryAddAsync_ShouldAddTheRowEnabledAndStampedWithTheClock()
    {
        // Act
        var added = await _sut.TryAddAsync("billing", "1", TestContext.Current.CancellationToken);

        // Assert
        var tenant = added.ShouldNotBeNull();
        (tenant.Name, tenant.StoreTenantId, tenant.IsDisabled, tenant.CreatedAt, tenant.UpdatedAt).ShouldBe(("billing", "1", false, Now, Now));
        (await _sut.ListAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem().Id.ShouldBe(tenant.Id);
    }

    [Fact]
    public async Task UpdateAsync_WhenANameIsGiven_ShouldRenameAndKeepTheRest()
    {
        // Arrange
        var billing = new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" };
        await _contexts.SeedAsync(billing);

        // Act
        var updated = await _sut.UpdateAsync(billing.Id, "invoicing", null, TestContext.Current.CancellationToken);

        // Assert
        var tenant = updated.ShouldNotBeNull();
        (tenant.Name, tenant.StoreTenantId, tenant.IsDisabled, tenant.UpdatedAt).ShouldBe(("invoicing", "1", false, Now));
    }

    [Fact]
    public async Task UpdateAsync_WhenTheNewNameIsAnotherTenants_ShouldThrowThatItExists()
    {
        // Arrange
        var billing = new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" };
        await _contexts.SeedAsync(billing, new Tenant { Id = Guid.NewGuid(), Name = "shipping", StoreTenantId = "2" });

        // Act & Assert
        await Should.ThrowAsync<TenantExistsException>(() => _sut.UpdateAsync(billing.Id, "shipping", null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateAsync_WhenTheNameGivenIsItsOwn_ShouldLeaveItBe()
    {
        // Arrange
        var billing = new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" };
        await _contexts.SeedAsync(billing);

        // Act
        var updated = await _sut.UpdateAsync(billing.Id, "billing", null, TestContext.Current.CancellationToken);

        // Assert
        updated.ShouldNotBeNull().Name.ShouldBe("billing");
    }

    [Fact]
    public async Task UpdateAsync_WhenDisabled_ShouldKeepItDisabled()
    {
        // Arrange
        var billing = new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" };
        await _contexts.SeedAsync(billing);

        // Act
        var updated = await _sut.UpdateAsync(billing.Id, null, true, TestContext.Current.CancellationToken);
        var listed = await _sut.ListAsync(TestContext.Current.CancellationToken);

        // Assert
        updated.ShouldNotBeNull().IsDisabled.ShouldBeTrue();
        listed.ShouldHaveSingleItem().IsDisabled.ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateAsync_WhenThereIsNoSuchTenant_ShouldGiveNothing()
    {
        // Act
        var updated = await _sut.UpdateAsync(Guid.NewGuid(), "invoicing", null, TestContext.Current.CancellationToken);

        // Assert
        updated.ShouldBeNull();
    }

    [Fact]
    public async Task ListAsync_ShouldGiveTheTenantsByName()
    {
        // Arrange
        await _contexts.SeedAsync(
            new Tenant { Id = Guid.NewGuid(), Name = "shipping", StoreTenantId = "2" },
            new Tenant { Id = Guid.NewGuid(), Name = "billing", StoreTenantId = "1" });

        // Act
        var tenants = await _sut.ListAsync(TestContext.Current.CancellationToken);

        // Assert
        tenants.Select(tenant => tenant.Name).ShouldBe(["billing", "shipping"]);
    }
}
