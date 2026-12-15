namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Uses SQLite's single native writer and typed RETURNING output within the Host transaction.</summary>
internal sealed partial class SqliteGraphMutationDialect : GraphRelationalMutationDialect
{
    internal static readonly SqliteGraphMutationDialect Instance = new();

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private readonly ConditionalWeakTable<GraphRelationalSessionLease, object> _writeOwners = new();

    internal override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";
    internal override bool ProtectionSurvivesSavepointRollback => true;

    // WHY: A TEMP trigger can observe a persistent table even though the main catalog has no trigger.
    // The existing writer reservation protects the main catalog for the rest of the transaction.
    internal override (string Sql, string Relation)? IndependentEdgeCheck(
        GraphRelationalMutationTable table
    ) => ("""
        SELECT EXISTS (SELECT 1 FROM main.sqlite_schema WHERE type = 'table' AND name = @relation COLLATE NOCASE)
            AND NOT EXISTS (SELECT 1 FROM main.sqlite_schema
                WHERE type = 'trigger' AND tbl_name = @relation COLLATE NOCASE)
            AND NOT EXISTS (SELECT 1 FROM temp.sqlite_schema
                WHERE type IN ('trigger', 'table', 'view') AND tbl_name = @relation COLLATE NOCASE)
        """, table.Store.Name);

    internal override async Task RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (lease.NativeTransaction is not SqliteTransaction { IsolationLevel: IsolationLevel.Serializable }
            || !await IsTransactionActiveAsync(lease, cancellationToken)
                .ConfigureAwait(false))
        {
            throw Incompatible();
        }

        var uncommittedCommand = lease.CreateCommand("PRAGMA read_uncommitted", cancellationToken);
        await using (uncommittedCommand.ConfigureAwait(false))
        {
            if (Convert.ToInt64(
                    await uncommittedCommand
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 0)
            {
                throw Incompatible();
            }
        }

        var queryOnlyCommand = lease.CreateCommand("PRAGMA query_only", cancellationToken);
        await using (queryOnlyCommand.ConfigureAwait(false))
        {
            if (Convert.ToInt64(
                    await queryOnlyCommand
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 0)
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
        lease.Validate(lease.Execution, cancellationToken);

        if (_writeOwners.TryGetValue(lease, out _))
        {
            return;
        }

        var sql = lease.Context.GetService<ISqlGenerationHelper>();
        var table = new GraphRelationalMutationTable(source.Metadata, sql);
        var writable =
            table.Properties.FirstOrDefault(property
                => property.GetComputedColumnSql(table.Store) is null
                && property.GetBeforeSaveBehavior() is PropertySaveBehavior.Save)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "SQLite native writer acquisition requires an actual writable mapped scalar.");

        var column = table.Column(writable);

        // WHY: An UPDATE with no matches upgrades an existing deferred transaction to SQLite's
        // native writer without changing a row or firing a row trigger. It never starts or commits Host work.
        var command = lease.CreateCommand(
            $$"""UPDATE {{table.Address}} SET {{column}} = {{column}} WHERE 0 = 1""",
            cancellationToken);

        await using var commandDisposal = command.ConfigureAwait(false);

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        lease.Validate(lease.Execution, cancellationToken);
        _writeOwners.Add(lease, new object());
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

    internal override ValueTask<bool> IsTransactionActiveAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.ValidateWitness(cancellationToken);
        var native = (SqliteConnection)lease.NativeConnection;

        return ValueTask.FromResult(native.Handle is { } handle && raw.sqlite3_get_autocommit(handle) == 0);
    }

    private static GraphQueryException Incompatible() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "SQLite graph writes require an active writable serializable Host transaction without dirty reads.");
}
