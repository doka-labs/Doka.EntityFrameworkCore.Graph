namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Provides PostgreSQL serializable protection and genuine native generated outputs.</summary>
internal sealed partial class PostgresGraphMutationDialect : GraphRelationalMutationDialect
{
    internal static readonly PostgresGraphMutationDialect Instance = new();

    internal override string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

    // WHY: Definition admission precedes the marker; reconciliation reacquires any touched row
    // lock acquired later before comparing its genuine stored before-image.
    internal override bool ProtectionSurvivesSavepointRollback => true;

    // WHY: Hold the DML relation lock before checking the actual schema-qualified table. Rules,
    // inherited rows and partition descendants can carry effects beyond this relation's triggers.
    internal override (string Sql, string Relation)? IndependentEdgeCheck(
        GraphRelationalMutationTable table
    ) => (
        $$"""
        LOCK TABLE {{table.Address}} IN ROW EXCLUSIVE MODE;
        SELECT EXISTS (
            SELECT 1 FROM pg_catalog.pg_class AS c
            WHERE c.oid = pg_catalog.to_regclass(@relation) AND c.relkind = 'r'
                AND NOT c.relhassubclass AND NOT c.relhasrules AND NOT c.relrowsecurity
                AND NOT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_trigger AS t WHERE t.tgrelid = c.oid AND NOT t.tgisinternal))
        """,
        table.Address);

    internal override async Task RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (lease.NativeTransaction is not NpgsqlTransaction { IsolationLevel: IsolationLevel.Serializable })
        {
            throw Incompatible();
        }

        // WHY: Locking an unchanged instance row does not refresh an earlier repeatable-read
        // snapshot. Serializable's native predicate protection covers absent edges and owner rows.
        var marker = "dg_probe_"
            + Guid
                .NewGuid()
                .ToString("N");

        var savepointCommand = lease.CreateCommand(SavepointSql(marker), cancellationToken);
        await using (savepointCommand.ConfigureAwait(false))
        {
            await savepointCommand
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var releaseCommand = lease.CreateCommand(ReleaseSql(marker), cancellationToken);
        await using (releaseCommand.ConfigureAwait(false))
        {
            await releaseCommand
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var isolationCommand = lease.CreateCommand("SHOW transaction_isolation", cancellationToken);
        await using (isolationCommand.ConfigureAwait(false))
        {
            if (await isolationCommand
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false) is not "serializable")
            {
                throw Incompatible();
            }
        }

        lease.Validate(lease.Execution, cancellationToken);
    }

    internal override async Task ProtectAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        var table = Table(lease, source.Metadata);

        // WHY: Local writers share the lifecycle anchor and lock their actual owners separately.
        // Relation protection preserves the bootstrap/DDL boundary without scanning every graph row.
        var command = lease.CreateCommand(
            $$"""LOCK TABLE {{table.Address}} IN ROW SHARE MODE""",
            cancellationToken);

        await using var commandDisposal = command.ConfigureAwait(false);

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

        var savepointCommand = lease.CreateCleanupCommand(SavepointSql(marker), cancellationToken);
        await using (savepointCommand.ConfigureAwait(false))
        {
            await savepointCommand
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var releaseCommand = lease.CreateCleanupCommand(ReleaseSql(marker), cancellationToken);
        await using (releaseCommand.ConfigureAwait(false))
        {
            await releaseCommand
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
