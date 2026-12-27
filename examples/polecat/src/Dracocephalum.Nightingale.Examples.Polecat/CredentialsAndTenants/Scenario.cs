using Dracocephalum.Nightingale.Client;
using Dracocephalum.Nightingale.Examples.Polecat.Common;

namespace Dracocephalum.Nightingale.Examples.Polecat.CredentialsAndTenants;

/// <summary>
/// Credentials and tenants against a Nightingale server, step by step: as the built-in
/// administrator, create an ops credential and a user bound to this scenario's tenant, see what
/// each may and may not do, have the user change its own password, create a second tenant and
/// a credential bound to it, see that credential kept to its tenant and its appends invisible to
/// the first tenant's user under the same stream name, disable the tenant and see its
/// credential refused, and delete what was made. The program prints the steps; the test project
/// asserts the report.
/// </summary>
public static class Scenario
{
    /// <summary>What the run observed, in the order the steps happened.</summary>
    /// <param name="Made">The names of the credentials the administrator created, in order.</param>
    /// <param name="ReaderRefusal">How the user's attempt to create a persistent subscription ended.</param>
    /// <param name="OperatorCreated">Whether the ops credential created the persistent subscription.</param>
    /// <param name="ReaderReadAfterPasswordChange">Whether the user read the stream under its new password.</param>
    /// <param name="Tenant">The second tenant, made during the run.</param>
    /// <param name="BoundRefusal">How the bound credential's read of the scenario's own tenant ended.</param>
    /// <param name="TenantRevision">The revision the bound credential's append reached in its own tenant.</param>
    /// <param name="TenantEvents">How many events the bound credential read back from its tenant's stream.</param>
    /// <param name="ReaderEvents">How many events the first tenant's user saw under the same stream name.</param>
    /// <param name="DisabledRefusal">How the bound credential's call ended once its tenant was disabled.</param>
    /// <param name="TenantSetUpAgain">What setting the second tenant up again by its name gave, once it was disabled.</param>
    /// <param name="Remaining">The credentials left when the run is done.</param>
    public sealed record Report(
        IReadOnlyList<string> Made,
        string ReaderRefusal,
        bool OperatorCreated,
        bool ReaderReadAfterPasswordChange,
        TenantInfo Tenant,
        string BoundRefusal,
        long TenantRevision,
        int TenantEvents,
        int ReaderEvents,
        string DisabledRefusal,
        TenantCreationResult TenantSetUpAgain,
        IReadOnlyList<string> Remaining);

    /// <summary>Runs the scenario.</summary>
    /// <param name="run">The run the scenario is part of: its database, its server, and a tenant for the scenario.</param>
    /// <param name="output">Where the steps are narrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async Task<Report> RunAsync(ExampleRun run, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        var tenant = await run.CreateTenantAsync("credentials-and-tenants", cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"1. Created the tenant {tenant.Name} for this scenario; the credentials made here are bound to it or to a second tenant.").ConfigureAwait(false);

        var server = run.Server;
        await using var asAdmin = server.ConnectAsAdministrator();
        await output.WriteLineAsync($"2. Connected to the run's server at {server.Address} as the built-in administrator, whose password is the server's configuration, naming no tenant: the management calls are above any.").ConfigureAwait(false);

        var admin = asAdmin.Client.Management;
        var made = new List<string>();
        foreach (var (name, password, role) in new[] { ("operator", "operator-password-12", CredentialRole.Ops), ("reader", "reader-password-12", CredentialRole.User) })
        {
            made.Add((await admin.CreateCredentialAsync(name, password, role, tenant.Id, cancellationToken).ConfigureAwait(false)).Name);
        }

        await output.WriteLineAsync($"3. As the administrator, created {string.Join(" and ", made)}, an ops credential and a user, both bound to this scenario's tenant.").ConfigureAwait(false);

        string readerRefusal;
        await using (var asReader = server.ConnectAs("reader", "reader-password-12"))
        {
            try
            {
                await asReader.Client.GetStream("orders-1").GetPersistentSubscription("billing").CreateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                readerRefusal = "nothing";
            }
            catch (AccessDeniedException refused)
            {
                readerRefusal = $"{nameof(AccessDeniedException)} ({refused.Required})";
            }
        }

        bool operatorCreated;
        await using (var asOperator = server.ConnectAs("operator", "operator-password-12"))
        {
            await asOperator.Client.GetStream("orders-1").GetPersistentSubscription("billing").CreateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            operatorCreated = (await asOperator.Client.ListPersistentSubscriptionsAsync("orders-1", cancellationToken).ConfigureAwait(false)).Count == 1;
        }

        await output.WriteLineAsync($"4. The user tried to create a persistent subscription and was refused: {readerRefusal}; the ops credential created it.").ConfigureAwait(false);

        bool readerReadAfterChange;
        await using (var asReader = server.ConnectAs("reader", "reader-password-12"))
        {
            await asReader.Client.Management.ChangeOwnPasswordAsync("reader-password-12", "reader-password-13", cancellationToken).ConfigureAwait(false);
        }

        await using (var asReader = server.ConnectAs("reader", "reader-password-13"))
        {
            await using var result = asReader.Client.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: cancellationToken);
            await result.StreamRange.ConfigureAwait(false);
            readerReadAfterChange = true;
        }

        await output.WriteLineAsync("5. The user changed its own password and read the stream under the new one.").ConfigureAwait(false);

        var acme = await admin.CreateTenantAsync(run.ReserveTenantName("acme"), cancellationToken).ConfigureAwait(false);
        await admin.CreateCredentialAsync("acme-reader", "acme-password-12", CredentialRole.User, acme.Id, cancellationToken).ConfigureAwait(false);
        string boundRefusal;
        await using (var asAcme = server.ConnectAs("acme-reader", "acme-password-12", tenant.Id))
        {
            try
            {
                await using var result = asAcme.Client.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: cancellationToken);
                await result.StreamRange.ConfigureAwait(false);
                boundRefusal = "nothing";
            }
            catch (TenantNotFoundException)
            {
                boundRefusal = nameof(TenantNotFoundException);
            }
        }

        await output.WriteLineAsync($"6. Created the tenant {acme.Name} ({acme.Id}) and a credential bound to it; naming this scenario's tenant with it was refused: {boundRefusal}.").ConfigureAwait(false);

        long tenantRevision;
        int tenantEvents;
        await using (var asAcme = server.ConnectAs("acme-reader", "acme-password-12"))
        {
            var placed = new EventData(Guid.NewGuid(), "order_placed", "{\"orderId\":\"acme-1\"}"u8.ToArray(), null);
            var paid = new EventData(Guid.NewGuid(), "order_paid", "{\"orderId\":\"acme-1\"}"u8.ToArray(), null);
            tenantRevision = (await asAcme.Client.GetStream("orders-1").AppendAsync(StreamState.NoStream, [placed, paid], cancellationToken).ConfigureAwait(false)).Revision;
            tenantEvents = await CountAsync(asAcme.Client, cancellationToken).ConfigureAwait(false);
        }

        int readerEvents;
        await using (var asReader = server.ConnectAs("reader", "reader-password-13"))
        {
            readerEvents = await CountAsync(asReader.Client, cancellationToken).ConfigureAwait(false);
        }

        await output.WriteLineAsync($"7. The bound credential appended to orders-1 in its tenant, reaching revision {tenantRevision}, and read {tenantEvents} events back; the first tenant's user sees {readerEvents} under the same name.").ConfigureAwait(false);

        await admin.UpdateTenantAsync(acme.Id, disabled: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        string disabledRefusal;
        await using (var asAcme = server.ConnectAs("acme-reader", "acme-password-12"))
        {
            try
            {
                await using var result = asAcme.Client.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: cancellationToken);
                await result.StreamRange.ConfigureAwait(false);
                disabledRefusal = "nothing";
            }
            catch (TenantDisabledException)
            {
                disabledRefusal = nameof(TenantDisabledException);
            }
        }

        // A provisioning script run again finds the tenant by its name and is given it as it is:
        // nothing is made, and a tenant someone disabled stays disabled.
        var setUpAgain = await admin.CreateTenantIfNotExistsAsync(acme.Name, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync($"8. Disabled the tenant: its credential's call ended with {disabledRefusal}. Setting the tenant up again by its name made nothing (created: {setUpAgain.Created}) and gave it as it is (disabled: {setUpAgain.Tenant.IsDisabled}).").ConfigureAwait(false);

        foreach (var name in new[] { "operator", "reader", "acme-reader" })
        {
            await admin.DeleteCredentialAsync(name, cancellationToken).ConfigureAwait(false);
        }

        var remaining = (await admin.ListCredentialsAsync(cancellationToken).ConfigureAwait(false)).Select(credential => credential.Name).ToList();
        await output.WriteLineAsync($"9. Deleted the credentials; {remaining.Count} remain.").ConfigureAwait(false);

        return new Report(made, readerRefusal, operatorCreated, readerReadAfterChange, acme, boundRefusal, tenantRevision, tenantEvents, readerEvents, disabledRefusal, setUpAgain, remaining);
    }

    /// <summary>How many events <c>orders-1</c> holds in the caller's tenant: none when the name is not a stream there.</summary>
    private static async Task<int> CountAsync(NightingaleClient client, CancellationToken cancellationToken)
    {
        await using var read = client.GetStream("orders-1").ReadAsync(Direction.Forwards, StreamPosition.Start, cancellationToken: cancellationToken);
        var count = 0;
        try
        {
            await foreach (var record in read.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                count += record is null ? 0 : 1;
            }
        }
        catch (StreamNotFoundException)
        {
            // The name is a stream in another tenant and none in this one.
        }

        return count;
    }
}
