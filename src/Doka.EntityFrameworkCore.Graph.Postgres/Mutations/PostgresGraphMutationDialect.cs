using System.Data;
using Npgsql;

namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Provides PostgreSQL serializable protection and genuine native generated outputs.</summary>
internal sealed partial class PostgresGraphMutationDialect : GraphRelationalMutationDialect
{
    internal static readonly PostgresGraphMutationDialect Instance = new();

    internal override string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

    // WHY: Definition admission precedes the marker; reconciliation reacquires any touched row
    // lock acquired later before comparing its genuine stored before-image.
    internal override bool ProtectionSurvivesSavepointRollback => true;

    internal override async ValueTask RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (lease.NativeTransaction is not NpgsqlTransaction transaction
            || transaction.IsolationLevel is not IsolationLevel.Serializable)
        {
            throw Incompatible();
        }

        // WHY: Locking an unchanged instance row does not refresh an earlier repeatable-read
        // snapshot. Serializable's native predicate protection covers absent edges and owner rows.
        var marker = "dg_probe_"
            + Guid
                .NewGuid()
                .ToString("N");

        await using (var command = lease.CreateCommand(SavepointSql(marker), cancellationToken))
        {
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await using (var command = lease.CreateCommand(ReleaseSql(marker), cancellationToken))
        {
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await using (var command = lease.CreateCommand("SHOW transaction_isolation", cancellationToken))
        {
            if (await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false) is not "serializable")
            {
                throw Incompatible();
            }
        }

        lease.Validate(lease.Execution, cancellationToken);
    }

    internal override async ValueTask ProtectAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        object graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        var table = Table(lease, source.Metadata);

        // WHY: Local writers share the lifecycle anchor and lock their actual owners separately.
        // Relation protection preserves the bootstrap/DDL boundary without scanning every graph row.
        await using var command = lease.CreateCommand(
            $$"""LOCK TABLE {{table.Address}} IN ROW SHARE MODE""",
            cancellationToken);

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        lease.Validate(lease.Execution, cancellationToken);
    }

    internal override string SavepointSql(
        string marker
    ) => $$"""SAVEPOINT {{marker}}""";

    internal override string RollbackSql(
        string marker
    ) => $$"""ROLLBACK TO SAVEPOINT {{marker}}""";

    internal override string ReleaseSql(
        string marker
    ) => $$"""RELEASE SAVEPOINT {{marker}}""";

    internal override string InsertReturningSql(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> slots,
        IReadOnlyList<(string Column, string StoreType)> returning
    ) => $$"""
        {{
            (columns.Count == 0
                ? $$"""INSERT INTO {{table}} DEFAULT VALUES"""
                : $$"""
                INSERT INTO {{table}} ({{string.Join(", ", columns)}})
                VALUES ({{string.Join(", ", slots)}})
                """)
        }} RETURNING {{string.Join(", ", returning.Select(value => value.Column))}}
        """;

    internal override string UpdateCountSql(
        string table,
        string assignments,
        string predicate
    ) => $$"""UPDATE {{table}} SET {{assignments}} WHERE {{predicate}} RETURNING 1""";

    internal override string DeleteCountSql(
        string table,
        string predicate
    ) => $$"""DELETE FROM {{table}} WHERE {{predicate}} RETURNING 1""";

    internal override async ValueTask<bool> IsTransactionActiveAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.ValidateWitness(cancellationToken);
        var marker = "dg_witness_"
            + Guid
                .NewGuid()
                .ToString("N");

        await using (var command = lease.CreateCleanupCommand(SavepointSql(marker), cancellationToken))
        {
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await using (var command = lease.CreateCleanupCommand(ReleaseSql(marker), cancellationToken))
        {
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        lease.ValidateWitness(cancellationToken);

        return true;
    }

    private static GraphQueryException Incompatible() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "PostgreSQL graph writes require an active serializable Host transaction for native phantom protection.");
}
