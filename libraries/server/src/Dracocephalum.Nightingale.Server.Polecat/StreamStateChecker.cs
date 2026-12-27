using System.Data;
using System.Globalization;
using System.Text;

using Microsoft.Data.SqlClient;

namespace Dracocephalum.Nightingale.Server.Polecat;

/// <summary>
/// Checks the streams an append to several streams names without writing them, in the append's own
/// transaction, after the store's statements and before its commit, under locks held to the commit:
/// the check holds at the commit, not only when it was read. A check that does not hold refuses the
/// whole append with every check that did not, numbered after the appends, as the caller gave them.
/// An append without checks adds no participant and pays nothing. Why the store's own check is not
/// used is <c>DESIGN.md</c>, seam 1.
/// </summary>
/// <param name="schema">The schema of the store's tables.</param>
/// <param name="tenantId">The tenant the append writes in.</param>
/// <param name="partitionedByTenant">Whether the store is partitioned by tenant, which keys its streams by the tenant's partition key too.</param>
/// <param name="checks">The checks, in the order the caller gave them.</param>
/// <param name="firstIndex">The index of the first check among the append's conditions: the number of appends before it.</param>
internal sealed class StreamStateChecker(string schema, string tenantId, bool partitionedByTenant, IReadOnlyList<StreamCheck> checks, int firstIndex) : global::Polecat.ITransactionParticipant
{
    /// <summary>
    /// The most checks one command makes: a parameter a check and one besides stay under the
    /// database's 2100 in a command. More checks take as many commands as they need, in the same
    /// transaction, each holding its locks to the commit.
    /// </summary>
    public const int ChecksPerCommand = 2000;

    /// <inheritdoc/>
    public async Task BeforeCommitAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken token)
    {
        var found = new Dictionary<string, long?>(StringComparer.Ordinal);
        for (var first = 0; first < checks.Count; first += ChecksPerCommand)
        {
            var count = Math.Min(ChecksPerCommand, checks.Count - first);
            await using var command = new SqlCommand(BuildSql(count), connection, transaction);
            command.Parameters.Add("@tenant", SqlDbType.VarChar, 250).Value = tenantId;
            for (var i = 0; i < count; i++)
            {
                command.Parameters.Add($"@stream{i}", SqlDbType.VarChar, 250).Value = checks[first + i].Stream;
            }

            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                found[reader.GetString(0)] = PlainStreamReader.ToLastRevision(reader.GetInt64(1));
            }
        }

        var conflicts = new List<StreamConflict>();
        for (var i = 0; i < checks.Count; i++)
        {
            var actual = found.GetValueOrDefault(checks[i].Stream);
            if (!StreamAppends.Holds(checks[i].ExpectedState, actual))
            {
                conflicts.Add(new StreamConflict(firstIndex + i, checks[i].Stream, checks[i].ExpectedState, actual));
            }
        }

        if (conflicts.Count > 0)
        {
            throw new StreamConflictsException(conflicts);
        }
    }

    private string BuildSql(int count)
    {
        // One statement for a command's checks, its own command, over the streams' key, in the tenant's
        // partition on a store partitioned by tenant. The update lock is held to the commit, and
        // is a range lock where a stream has no row, so no stream can be begun under a checked
        // name either.
        var sql = new StringBuilder();
        sql.Append(CultureInfo.InvariantCulture, $"SELECT s.id, s.version FROM {SqlIdentifier.Quote(schema)}.[pc_streams] AS s WITH (UPDLOCK, HOLDLOCK) WHERE s.tenant_id = @tenant AND s.id IN (");
        for (var i = 0; i < count; i++)
        {
            sql.Append(CultureInfo.InvariantCulture, $"{(i == 0 ? string.Empty : ", ")}@stream{i}");
        }

        sql.Append(')');
        if (partitionedByTenant)
        {
            sql.Append(CultureInfo.InvariantCulture, $" AND s.[{Data.EventsDbContext.TenantPartitionColumn}] = (SELECT p.ordinal FROM {SqlIdentifier.Quote(schema)}.[pc_tenant_partitions] AS p WHERE p.tenant_id = @tenant)");
        }

        return sql.ToString();
    }
}
