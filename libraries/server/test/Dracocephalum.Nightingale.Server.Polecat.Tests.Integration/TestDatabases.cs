using System.Globalization;
using System.Security.Cryptography;

using Dracocephalum.Nightingale.Server.Auth;
using Dracocephalum.Nightingale.Server.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Dracocephalum.Nightingale.Server.Polecat.Tests.Integration;

/// <summary>
/// The local SQL Server the integration tests use, reached through the master connection string
/// in the <c>NIGHTINGALE_SQLSERVER</c> environment variable or the generic local default, and the
/// few things a test does to a database around the server: name one, provision one by hand, host
/// the backend against it, and drop it afterwards, pass or fail.
/// </summary>
internal static class TestDatabases
{
    private const string EnvironmentVariable = "NIGHTINGALE_SQLSERVER";
    private const string DefaultMaster = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Command Timeout=300";

    /// <summary>Gets the master connection string.</summary>
    public static string Master { get; } = Environment.GetEnvironmentVariable(EnvironmentVariable) ?? DefaultMaster;

    /// <summary>A database name no other run uses.</summary>
    /// <returns>The name.</returns>
    public static string NewName() => "nightingale_test_" + RandomNumberGenerator.GetHexString(8, lowercase: true);

    /// <summary>The connection string of a database on the test server.</summary>
    /// <param name="name">The database name.</param>
    /// <returns>The connection string.</returns>
    public static string ConnectionStringFor(string name) => new SqlConnectionStringBuilder(Master) { InitialCatalog = name }.ConnectionString;

    /// <summary>Creates an empty database by hand, as a database administrator would provision one.</summary>
    /// <param name="name">The database name.</param>
    /// <param name="collation">The collation to create it with; the server's default collation when null.</param>
    /// <returns>A task that completes when the database exists.</returns>
    public static Task CreateEmptyAsync(string name, string? collation = NightingaleOptions.StoreOptions.DefaultCollation) =>
        ExecuteOnMasterAsync(collation is null
            ? string.Format(CultureInfo.InvariantCulture, "CREATE DATABASE [{0}]", name)
            : string.Format(CultureInfo.InvariantCulture, "CREATE DATABASE [{0}] COLLATE {1}", name, collation));

    /// <summary>Runs a statement in a database.</summary>
    /// <param name="name">The database name.</param>
    /// <param name="sql">The statement.</param>
    /// <returns>A task that completes when the statement has run.</returns>
    public static async Task ExecuteAsync(string name, string sql)
    {
        await using var connection = new SqlConnection(ConnectionStringFor(name));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Runs a query in a database and returns the first column of the first row.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="name">The database name.</param>
    /// <param name="sql">The query.</param>
    /// <returns>The value.</returns>
    public static async Task<T> ScalarAsync<T>(string name, string sql)
    {
        await using var connection = new SqlConnection(ConnectionStringFor(name));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Drops a database if it exists, closing every connection to it first.</summary>
    /// <param name="name">The database name.</param>
    /// <returns>A task that completes when the database is gone.</returns>
    public static Task DropAsync(string name)
    {
        SqlConnection.ClearAllPools();
        return ExecuteOnMasterAsync(string.Format(
            CultureInfo.InvariantCulture,
            "IF DB_ID('{0}') IS NOT NULL BEGIN ALTER DATABASE [{0}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{0}]; END",
            name));
    }

    /// <summary>
    /// Hosts the backend against a database exactly as a production host would, through the same
    /// registration, in <see cref="SchemaMode.Initialize"/> unless the options say otherwise, since
    /// most tests start on a database nobody has initialized. What the host logs is kept, not
    /// printed: <see cref="Logged"/> reads it.
    /// </summary>
    /// <param name="name">The database name.</param>
    /// <param name="configure">Adjusts the options.</param>
    /// <returns>The started host; stop and dispose it when done.</returns>
    public static async Task<IHost> StartHostAsync(string name, Action<NightingaleOptions>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddFakeLogging();
        builder.Services.AddNightingalePolecat(ConnectionStringFor(name), TestAuth.Off(Initializing(configure)));
        var host = builder.Build();
        try
        {
            await host.StartAsync();
        }
        catch
        {
            host.Dispose();
            throw;
        }

        return host;
    }

    /// <summary>
    /// Makes an initialized store without the server: the event store's tables from its creation
    /// script, run as one command, then what the server itself does after applying them, the
    /// gateway's migrations and, in one transaction, the rows that record what the store was made from. The server's
    /// own way compares the database with what the store expects, and the first comparison in a
    /// database costs many seconds of query compilation; a test that is not about initialization
    /// has no use for it. <c>StoreCreationTests</c> holds a store made this way equal to one the
    /// server initialized.
    /// </summary>
    /// <param name="name">The database name; the database must not exist.</param>
    /// <param name="configure">Adjusts the options, as for the host that will serve the store; the database is created with the collation they name.</param>
    /// <returns>A task that completes when the store is there.</returns>
    public static async Task ProvisionAsync(string name, Action<NightingaleOptions>? configure = null)
    {
        var options = new NightingaleOptions();
        configure?.Invoke(options);
        await CreateEmptyAsync(name, options.Store.Collation ?? NightingaleOptions.StoreOptions.DefaultCollation);
        await ProvisionBesideAsync(name, configure);
    }

    /// <summary>
    /// The same as <see cref="ProvisionAsync"/> in a database that exists, beside what it holds:
    /// a second store in schemas of its own, as an administrator provisions one, since the server
    /// initializes only an empty database.
    /// </summary>
    /// <param name="name">The database name; the database must exist.</param>
    /// <param name="configure">Adjusts the options, as for the host that will serve the store.</param>
    /// <returns>A task that completes when the store is there.</returns>
    public static async Task ProvisionBesideAsync(string name, Action<NightingaleOptions>? configure = null)
    {
        var options = new NightingaleOptions();
        configure?.Invoke(options);
        var collation = options.Store.Collation ?? NightingaleOptions.StoreOptions.DefaultCollation;
        await using var provider = Backend(name, configure);
        await CreateStoreTablesAsync(name, provider);
        var schema = provider.GetRequiredService<StoreSchema>();
        await schema.MigrateAsync(CancellationToken.None);
        await schema.WriteInitializationAsync(
            new StoreSettings
            {
                Schema = options.Store.Schema,
                Collation = collation,
                Partitioning = options.Store.Partitioning,
                AssignOrdinals = options.Store.AssignOrdinals,
            },
            TimeProvider.System.GetUtcNow(),
            "a test",
            CancellationToken.None);
    }

    /// <summary>
    /// Hosts the backend against a store made by <see cref="ProvisionAsync"/>, with fast boot on,
    /// so the start takes the recorded hash for the store's tables and compares nothing.
    /// </summary>
    /// <param name="name">The database name; the database must not exist.</param>
    /// <param name="configure">Adjusts the options.</param>
    /// <returns>The started host; stop and dispose it when done.</returns>
    public static async Task<IHost> StartProvisionedHostAsync(string name, Action<NightingaleOptions>? configure = null)
    {
        await ProvisionAsync(name, configure);
        return await StartHostAsync(name, FastBoot(configure));
    }

    /// <summary>The same options, with fast boot on.</summary>
    /// <param name="configure">Adjusts the options.</param>
    /// <returns>The adjustment, followed by turning fast boot on.</returns>
    public static Action<NightingaleOptions> FastBoot(Action<NightingaleOptions>? configure = null) => options =>
    {
        configure?.Invoke(options);
        options.FastBoot = true;
    };

    /// <summary>The same options, in <see cref="SchemaMode.Initialize"/> unless they say otherwise.</summary>
    /// <param name="configure">Adjusts the options.</param>
    /// <returns>Initialize mode, followed by the adjustment.</returns>
    public static Action<NightingaleOptions> Initializing(Action<NightingaleOptions>? configure = null) => options =>
    {
        options.SchemaMode = SchemaMode.Initialize;
        configure?.Invoke(options);
    };

    /// <summary>
    /// An initialization that died after the gateway's migrations and before the record of the
    /// store: the event store's tables and the gateway's, and no row in any of them but the
    /// migrations' history.
    /// </summary>
    /// <param name="name">The database name; the database must not exist.</param>
    /// <returns>A task that completes when the database is in that state.</returns>
    public static async Task LeaveInitializationUnfinishedAsync(string name)
    {
        await CreateEmptyAsync(name);
        await using var provider = Backend(name, configure: null);
        await CreateStoreTablesAsync(name, provider);
        await provider.GetRequiredService<StoreSchema>().MigrateAsync(CancellationToken.None);
    }

    /// <summary>
    /// The first half of an initialization alone, in a database that exists and is empty: the
    /// event store's tables from its creation script and nothing of the gateway's. What a start
    /// that died before the gateway's migrations leaves behind.
    /// </summary>
    /// <param name="name">The database name.</param>
    /// <param name="configure">Adjusts the options, as for the host that will serve the store.</param>
    /// <returns>A task that completes when the store's tables are there.</returns>
    public static async Task CreateStoreTablesAsync(string name, Action<NightingaleOptions>? configure = null)
    {
        await using var provider = Backend(name, configure);
        await CreateStoreTablesAsync(name, provider);
    }

    /// <summary>The store a host registered.</summary>
    /// <returns>The store.</returns>
    public static IStreamStore Store(this IHost host) => host.Services.GetRequiredService<IStreamStore>();

    /// <summary>
    /// Creates a tenant as the server's management does, the store readied before its row, through
    /// a manager over the host's tenants table, provisioner and directory: a host of the backend
    /// alone registers those and not the manager.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="name">The tenant's name.</param>
    /// <returns>The tenant's row.</returns>
    public static Task<Tenant> CreateTenantAsync(this IHost host, string name)
    {
        var call = new CallContext(new Authorizer());
        call.Open(NightingalePrincipal.Anonymous, TenantSelection.None);
        return new TenantManager(
                host.Services.GetRequiredService<ITenantRepository>(),
                host.Services.GetRequiredService<ITenantProvisioner>(),
                host.Services.GetRequiredService<TenantDirectory>(),
                call)
            .CreateAsync(name, TestContext.Current.CancellationToken);
    }

    /// <summary>The tail a host registered: the one of the process while the sequence is shared.</summary>
    /// <returns>The tail.</returns>
    public static IStoreTail Tail(this IHost host) => host.Services.GetRequiredService<IStoreTail>();

    /// <summary>What a host started by <see cref="StartHostAsync"/> has logged so far, oldest first.</summary>
    /// <returns>The entries.</returns>
    public static IReadOnlyList<FakeLogRecord> Logged(this IHost host) => host.Services.GetRequiredService<FakeLogCollector>().GetSnapshot();

    /// <summary>The backend's services registered against a database, without a host around them.</summary>
    private static ServiceProvider Backend(string name, Action<NightingaleOptions>? configure)
    {
        var services = new ServiceCollection();
        services.AddNightingalePolecat(ConnectionStringFor(name), TestAuth.Off(configure));
        return services.BuildServiceProvider();
    }

    private static async Task CreateStoreTablesAsync(string name, ServiceProvider provider)
    {
        var store = provider.GetRequiredService<global::Polecat.IDocumentStore>();
        foreach (var database in await store.Options.Tenancy!.BuildDatabasesAsync())
        {
            await ExecuteAsync(name, database.ToDatabaseScript());
        }
    }

    private static async Task ExecuteOnMasterAsync(string sql)
    {
        await using var connection = new SqlConnection(Master);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
