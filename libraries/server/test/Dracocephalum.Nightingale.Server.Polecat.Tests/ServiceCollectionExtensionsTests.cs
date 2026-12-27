using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Dracocephalum.Nightingale.Server.Polecat.Tests;

/// <summary>
/// The registration reads configuration only; nothing here opens a connection.
/// </summary>
public sealed class ServiceCollectionExtensionsTests
{
    private const string ConnectionString = "Server=example;Database=nightingale;Trusted_Connection=True";

    [Fact]
    public void AddNightingalePolecat_WhenConnectionStringIsMissing_ShouldNameTheKeyItLookedFor()
    {
        // Arrange
        var configuration = Configuration(("Nightingale:ConnectionStringName", "Store"));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain("ConnectionStrings:Store");
    }

    [Fact]
    public void AddNightingalePolecat_ShouldBindTheSectionAndDefaultTheConnectionStringName()
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:SchemaMode", "Initialize"),
            ("Nightingale:IndexMigrationStatementTimeout", "02:30:00"),
            ("Nightingale:SchemaLockWaitTimeout", "00:01:00"),
            ("Nightingale:FastBoot", "true"),
            ("Nightingale:TailPollingInterval", "00:00:00.250"),
            ("Nightingale:Store:Collation", "Latin1_General_100_BIN2"),
            ("Nightingale:Store:Partitioning", "ArchivedStream"),
            ("Nightingale:Deletion:Allowed", "Archive"));
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(configuration);

        // Assert
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<NightingaleOptions>();
        options.ShouldSatisfyAllConditions(
            bound => bound.ConnectionStringName.ShouldBe("Nightingale"),
            bound => bound.SchemaMode.ShouldBe(SchemaMode.Initialize),
            bound => bound.IndexMigrationStatementTimeout.ShouldBe(TimeSpan.FromHours(2.5)),
            bound => bound.SchemaLockWaitTimeout.ShouldBe(TimeSpan.FromMinutes(1)),
            bound => bound.FastBoot.ShouldBeTrue(),
            bound => bound.TailPollingInterval.ShouldBe(TimeSpan.FromMilliseconds(250)),
            bound => bound.Store.Collation.ShouldBe("Latin1_General_100_BIN2"),
            bound => bound.Store.Partitioning.ShouldBe(PartitioningMode.ArchivedStream),
            bound => bound.Deletion.Allowed.ShouldBe(DeletionLevel.Archive));
        provider.GetRequiredService<NightingaleOptionsBase>().ShouldBeSameAs(options);
        provider.GetRequiredService<IStreamStore>().ShouldBeOfType<PolecatStreamStore>();
    }

    [Fact]
    public void AddNightingalePolecat_WhenPartitioningIsNotAKnownMode_ShouldRefuseAtRegistration()
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:Store:Partitioning", "Sideways"));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain("Sideways");
    }

    [Theory]
    [InlineData("Everything")]
    [InlineData("7")]
    public void AddNightingalePolecat_WhenTheDeletionLevelIsNotANamedOne_ShouldRefuseAtRegistration(string level)
    {
        // Arrange: a number binds unchecked, and one above the highest level would allow everything.
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:Deletion:Allowed", level));
        var services = new ServiceCollection();

        // Act & Assert
        Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration)).Message.ShouldContain(level);
    }

    [Fact]
    public void AddNightingalePolecat_WhenTheSchemaModeIsNotAKnownOne_ShouldRefuseAtRegistration()
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:SchemaMode", "7"));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain("Nightingale:SchemaMode");
        exception.Message.ShouldContain("Verify, Migrate, Initialize");
    }

    [Theory]
    [InlineData("Nightingale:IndexMigrationStatementTimeout", "00:00:00")]
    [InlineData("Nightingale:IndexMigrationStatementTimeout", "-00:00:01")]
    [InlineData("Nightingale:SchemaLockWaitTimeout", "00:00:00")]
    [InlineData("Nightingale:SchemaLockWaitTimeout", "-00:00:01")]
    public void AddNightingalePolecat_WhenASchemaTimeoutIsNotPositive_ShouldRefuseAtRegistration(string key, string configured)
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            (key, configured));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain(key);
        exception.Message.ShouldContain("must be positive");
    }

    [Fact]
    public void AddNightingalePolecat_ByDefault_ShouldGiveAnIndexBatchAnHourAndALockWaitHalfAMinute()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(Configuration(("ConnectionStrings:Nightingale", ConnectionString)));
        using var provider = services.BuildServiceProvider();

        // Assert: long enough for an index over a large table, never unbounded; and a wait for a
        // table short enough that the system being served is not frozen behind it for long.
        var options = provider.GetRequiredService<NightingaleOptions>();
        options.IndexMigrationStatementTimeout.ShouldBe(TimeSpan.FromHours(1));
        options.SchemaLockWaitTimeout.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void AddNightingalePolecat_ByDefault_ShouldOnlyVerifyTheDatabase()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(Configuration(("ConnectionStrings:Nightingale", ConnectionString)));
        using var provider = services.BuildServiceProvider();

        // Assert: a server assumes its database is ready, as a service assumes its migrations ran.
        provider.GetRequiredService<NightingaleOptions>().SchemaMode.ShouldBe(SchemaMode.Verify);
    }

    [Fact]
    public void AddNightingalePolecat_WhenAnAppendMayCarryNoEvents_ShouldRefuseAtRegistration()
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:MaxEventsPerAppend", "0"));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain("Nightingale:MaxEventsPerAppend");
        exception.Message.ShouldContain("must be at least 1");
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:01")]
    public void AddNightingalePolecat_WhenTheTailPollingIntervalIsNotPositive_ShouldRefuseAtRegistration(string configured)
    {
        // Arrange
        var configuration = Configuration(
            ("ConnectionStrings:Nightingale", ConnectionString),
            ("Nightingale:TailPollingInterval", configured));
        var services = new ServiceCollection();

        // Act
        var exception = Should.Throw<InvalidOperationException>(() => services.AddNightingalePolecat(configuration));

        // Assert
        exception.Message.ShouldContain("Nightingale:TailPollingInterval");
        exception.Message.ShouldContain("must be positive");
    }

    [Fact]
    public void AddNightingalePolecat_ByDefault_ShouldRestASecondBetweenLooksOnceCaughtUp()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(Configuration(("ConnectionStrings:Nightingale", ConnectionString)));
        using var provider = services.BuildServiceProvider();

        // Assert: the store's own slow polling time, so the two tails rest alike.
        provider.GetRequiredService<NightingaleOptions>().TailPollingInterval.ShouldBe(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void AddNightingalePolecat_WhenNoLimitIsConfigured_ShouldLeaveAnAppendsEventsUnlimited()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(Configuration(("ConnectionStrings:Nightingale", ConnectionString)));
        using var provider = services.BuildServiceProvider();

        // Assert
        provider.GetRequiredService<NightingaleOptions>().MaxEventsPerAppend.ShouldBeNull();
    }

    [Fact]
    public void AddNightingalePolecat_WithALimitAboveOneCommandOfTheStore_ShouldAcceptIt()
    {
        // Arrange: the store writes an append in as many commands as it needs, so the backend
        // puts no ceiling of its own on the host's limit.
        var services = new ServiceCollection();

        // Act
        services.AddNightingalePolecat(Configuration(("ConnectionStrings:Nightingale", ConnectionString), ("Nightingale:MaxEventsPerAppend", "5000")));
        using var provider = services.BuildServiceProvider();

        // Assert
        provider.GetRequiredService<NightingaleOptions>().MaxEventsPerAppend.ShouldBe(5000);
    }

    /// <summary>A configuration of these values, with authentication off unless a value says otherwise: it is on by default and wants the administrator's password.</summary>
    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)).Prepend(new KeyValuePair<string, string?>("Nightingale:Auth:Enabled", "false")))
            .Build();
}
