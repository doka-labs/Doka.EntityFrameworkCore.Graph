namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Supplies bounded SQL Server transaction, lock and native OUTPUT behavior.</summary>
internal sealed partial class SqlServerGraphMutationDialect : GraphRelationalMutationDialect
{
    internal static readonly SqlServerGraphMutationDialect Instance = new();
    internal override string ProviderName => "Microsoft.EntityFrameworkCore.SqlServer";
    internal override bool ProtectionSurvivesSavepointRollback => true;
    internal override bool HasScalarAffectedCount => true;
    internal override bool RequiresPhysicalOutputDomain => true;

    internal override async ValueTask RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (lease.NativeTransaction is not SqlTransaction { IsolationLevel: IsolationLevel.Serializable })
        {
            throw Incompatible();
        }

        const string sql = """
            SELECT XACT_STATE(), @@TRANCOUNT, transaction_isolation_level
            FROM sys.dm_exec_sessions
            WHERE session_id = @@SPID
            """;

        var command = lease.CreateCommand(sql, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        if (!await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false)
            || Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) != 1
            || Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture) < 1
            || Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture) != 4)
        {
            throw Incompatible();
        }

        lease.Validate(lease.Execution, cancellationToken);
    }

    internal override async ValueTask ProtectAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        var table = new GraphRelationalMutationTable(
            source.Metadata,
            lease.Context.GetService<ISqlGenerationHelper>());

        var command = lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var values = new Dictionary<IProperty, object?>();

        if (source.GraphKey is { BindingKind: GraphEndpointBindingKind.Direct } scope)
        {
            var components = graphKey.Split(scope);

            for (var index = 0; index < scope.Components.Count; index++)
            {
                if (scope.Components[index].Property is { } property)
                {
                    values.Add(property.Metadata, components[index]);
                }
            }
        }

        // WHY: SERIALIZABLE plus native update/range locks covers absent physical coordinates.
        // A source without local scope columns uses its complete table; it never guesses a join inverse.
        command.CommandText = $$"""
            SELECT 1 FROM {{table.Address}} WITH (UPDLOCK, HOLDLOCK)
            WHERE {{table.Match(command, values)}}
            """;

        await GraphRelationalMutationProtection
            .DrainAsync(command, lease, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override string SavepointSql(
        string marker
    ) => $$"""SAVE TRANSACTION {{marker}}""";

    internal override string RollbackSql(
        string marker
    ) => $$"""ROLLBACK TRANSACTION {{marker}}""";

    internal override string? ReleaseSql(
        string marker
    ) => null;

    internal override string InsertReturningSql(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> slots,
        IReadOnlyList<(string Column, string StoreType)> returning
    )
    {
        var output = string.Join(", ", returning.Select(value => value.Column));
        var declaration = string.Join(
            ", ",
            returning.Select(value => $$"""{{value.Column}} {{OutputType(value.StoreType)}} NULL"""));

        var inserted = string.Join(", ", returning.Select(value => $$"""INSERTED.{{value.Column}}"""));

        // WHY: OUTPUT INTO also supports tables with enabled triggers; direct OUTPUT does not.
        // Exact native locator reinspection remains the common store's responsibility.
        return $$"""
            DECLARE @dg_output TABLE ({{declaration}}); INSERT INTO {{table}}{{
                (columns.Count == 0
                    ? string.Empty
                    : $$""" ({{string.Join(", ", columns)}})""")
            }}
            OUTPUT {{inserted}} INTO @dg_output ({{output}}) {{
                (columns.Count == 0
                    ? "DEFAULT VALUES"
                    : $$"""VALUES ({{string.Join(", ", slots)}})""")
            }}; SELECT {{output}}
            FROM @dg_output
            """;
    }

    internal override string UpdateCountSql(
        string table,
        string assignments,
        string predicate
    ) => $$"""
        DECLARE @dg_changed TABLE (N int); UPDATE {{table}}
        SET {{assignments}}
        OUTPUT 1 INTO @dg_changed
        WHERE {{predicate}}; SELECT COUNT_BIG(*)
        FROM @dg_changed
        """;

    internal override string DeleteCountSql(
        string table,
        string predicate
    ) => $$"""
        DECLARE @dg_changed TABLE (N int); DELETE
        FROM {{table}}
        OUTPUT 1 INTO @dg_changed
        WHERE {{predicate}}; SELECT COUNT_BIG(*)
        FROM @dg_changed
        """;

    internal override async ValueTask<bool> IsTransactionActiveAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        var command = lease.CreateCleanupCommand("SELECT XACT_STATE(), @@TRANCOUNT", cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        var active = await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false)
            && Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) == 1
            && Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture) > 0;

        lease.ValidateWitness(cancellationToken);

        return active;
    }

    private static string OutputType(
        string type
    ) => type.ToLowerInvariant() is "rowversion" or "timestamp"
        ? "binary(8)"
        : type;

    private static GraphQueryException Incompatible() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "SQL Server graph writes require an active committable serializable Host transaction.");
}
