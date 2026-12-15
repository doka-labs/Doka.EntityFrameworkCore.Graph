namespace Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations;

/// <summary>Proves the condition of a journal as a group before allowing any transition.</summary>
internal static class GraphJournalEvidence
{
    /// <summary>Classifies the complete journal using live catalog and ownership evidence.</summary>
    internal static async Task<SafeMigrationExtensionEvidence> InspectAsync(
        GraphJournalOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var mapping = operation.Mapping;
        if (mapping.IsMySql == context.Database.IsMariaDb())
        {
            throw new NotSupportedException("The graph journal revision and configured database engine differ.");
        }

        var wrongServer = mapping.IsMySql
            ? "VERSION() LIKE '%MariaDB%'"
            : "VERSION() NOT LIKE '%MariaDB%'";

        var qualification = MySqlGraphJournalCatalog.Qualification(mapping, operation.Schema.TriggerProof);
        var reverse = MySqlGraphJournalCatalog.ReverseIndexSql(mapping);
        var names = operation.Schema.TriggerNames
            ?? throw new InvalidOperationException("The graph journal is missing its ownership inventory.");

        var identifiers = string.Join(", ", names.Select(name => $"'{name}'"));

        // WHY: Check reserved names independently of the expected source tables. A trigger bound
        // to an unrelated table must block installation even if neither journal table exists.
        var sql = $$"""
            SELECT CASE
                WHEN {{wrongServer}} OR DATABASE() IS NULL THEN 0
                WHEN NOT EXISTS (
                    SELECT 1 FROM information_schema.TABLES
                    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ('doka_graph_capture','doka_graph_changes')
                ) AND NOT EXISTS (
                    SELECT 1 FROM information_schema.TRIGGERS
                    WHERE TRIGGER_SCHEMA = DATABASE() AND TRIGGER_NAME IN ({{identifiers}})
                ) THEN 1
                WHEN ({{qualification}}) = 1 AND ({{reverse}}) IS NOT NULL AND ({{Ownership(operation)}}) THEN 2
                ELSE 3
            END
            """;

        var result = await ExecuteAsync(context, sql, cancellationToken)
            .ConfigureAwait(false);

        return Convert.ToInt32(result, CultureInfo.InvariantCulture) switch
        {
            1 => new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Absent),
            2 => new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Present),
            3 => await DiagnoseAsync(context, names, cancellationToken)
                .ConfigureAwait(false),
            _ => new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Unknown),
        };
    }

    /// <summary>Checks host dependencies after earlier migration operations have taken effect.</summary>
    internal static async Task ValidateAsync(
        GraphJournalOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var state = await InspectAsync(operation, context, cancellationToken)
            .ConfigureAwait(false);

        var expected = operation.Remove
            ? SafeMigrationExtensionState.Present
            : SafeMigrationExtensionState.Absent;

        if (state.State != expected)
        {
            throw new InvalidOperationException($"Graph journal transition requires {expected}, found {state.State}.");
        }

        if (operation.Remove)
        {
            return;
        }

        // WHY: The host tables may have been created earlier in this migration. Validate the
        // final column domains, FK actions and existing references only after that DDL has run.
        await ExecuteAsync(context, operation.Schema.Install[0], cancellationToken)
            .ConfigureAwait(false);

        var reverse = MySqlGraphJournalCatalog.ReverseIndexSql(operation.Mapping);
        if (await ExecuteAsync(context, reverse, cancellationToken)
                .ConfigureAwait(false) is null or DBNull)
        {
            throw new InvalidOperationException("The graph journal requires its reverse endpoint index.");
        }
    }

    private static async Task<SafeMigrationExtensionEvidence> DiagnoseAsync(
        DbContext context,
        IReadOnlyList<string> triggers,
        CancellationToken cancellationToken
    )
    {
        // WHY: Diagnostics may expose only the fixed private names. A foreign trigger's body,
        // table comment, owner text or host schema must never enter a migration report.
        string[] expected = ["doka_graph_capture", "doka_graph_changes", .. triggers];
        var checks = expected.Select((name, index) => index < 2
            ? $"""
            EXISTS (SELECT 1 FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_NAME = '{name}')
            """
            : $"""
            EXISTS (SELECT 1 FROM information_schema.TRIGGERS
                WHERE TRIGGER_SCHEMA = DATABASE() AND BINARY TRIGGER_NAME = '{name}')
            """);

        var sql = $$"""SELECT CONVERT(CONCAT({{string.Join(", ", checks)}}) USING ascii)""";
        var value = await ExecuteAsync(context, sql, cancellationToken)
            .ConfigureAwait(false);

        var bits = Convert.ToString(value, CultureInfo.InvariantCulture);
        if (bits?.Length != expected.Length)
        {
            return new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Unknown);
        }

        var missing = string.Join(",", expected.Where((_, index) => bits[index] == '0'));
        var difference = missing.Length is 0
            ? new SafeMigrationFacetDifference("journal_definition", "exact", "owner or schema mismatch")
            : new SafeMigrationFacetDifference("journal_members", "complete", "missing " + missing);

        return new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Different, difference);
    }

    private static string Ownership(
        GraphJournalOperation operation
    ) => $$"""
        (SELECT COUNT(*) = 2 FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_NAME IN ('doka_graph_capture','doka_graph_changes')
            AND BINARY TABLE_COMMENT = 'dg1:{{operation.Digest}}')
        AND (SELECT COUNT(*) = 9 FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_NAME IN ('doka_graph_capture','doka_graph_changes'))
        AND (SELECT COUNT(*) = 4 AND SUM(
            INDEX_NAME = 'doka_graph_owner' AND TABLE_NAME = 'doka_graph_changes'
            AND INDEX_TYPE = 'BTREE' AND NON_UNIQUE = 1 AND SUB_PART IS NULL
            AND {{(operation.Mapping.IsMySql ? "IS_VISIBLE = 'YES'" : "IGNORED = 'NO'")}}
            AND ((SEQ_IN_INDEX = 1 AND COLUMN_NAME = 'owner_id') OR (SEQ_IN_INDEX = 2 AND COLUMN_NAME = 'id'))
        ) = 2 FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_NAME IN ('doka_graph_capture','doka_graph_changes'))
        AND NOT EXISTS (SELECT 1 FROM information_schema.KEY_COLUMN_USAGE
            WHERE REFERENCED_TABLE_SCHEMA = DATABASE()
            AND REFERENCED_TABLE_NAME IN ('doka_graph_capture','doka_graph_changes')
            AND (TABLE_SCHEMA <> DATABASE() OR BINARY TABLE_NAME <> 'doka_graph_changes'))
        """;

    private static async Task<object?> ExecuteAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var connection = context.Database.GetDbConnection();
        var open = connection.State is ConnectionState.Closed;

        if (open)
        {
            await context
                .Database
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            var command = connection.CreateCommand();
            await using var commandScope = command.ConfigureAwait(false);
            command.CommandText = sql;
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            if (context.Database.GetCommandTimeout() is { } timeout)
            {
                command.CommandTimeout = timeout;
            }

            return await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (open)
            {
                await context
                    .Database
                    .CloseConnectionAsync()
                    .ConfigureAwait(false);
            }
        }
    }
}
