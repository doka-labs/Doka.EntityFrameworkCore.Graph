namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Rejects substituted catalog results before they can certify native table protection.</summary>
public sealed partial class GraphNativeMetadataOriginTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeMetadataOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each later metadata authority independently of the runtime engine baseline.</summary>
    public static TheoryData<string, string> DirectCatalogs
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, "table");
                result.Add(targets[index].Alias, "column");
            }

            return result;
        }
    }

    // WHY: MySQL has no temporary-status catalog column; MariaDB 10.11 also hides the shadow.
    // Preserve that actual lack of evidence rather than manufacturing a permanent-table result.
    private static long? ExpectedTemporaryRows(
        MySqlGraphRuntimeFacts nativeFacts
    ) => true switch
    {
        _ when !nativeFacts.IsMariaDb => null,
        _ => true switch
        {
            _ when nativeFacts.VersionText.StartsWith("10.11.", StringComparison.Ordinal) => 0L,
            _ => 1L,
        },
    };

    /// <summary>Observes the real shadow while preserving an engine's absent catalog status.</summary>
    private static async Task<long?> ObserveTemporaryAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        if (MySqlTestSessionFacts.IsMariaDb(context))
        {
            return await ScalarAsync(
                context,
                """
                SELECT COUNT(*) FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeGraphs' AND TEMPORARY = 'Y'
                """,
                cancellationToken);
        }

        var temporaryColumns = await ScalarAsync(
            context,
            """
            SELECT COUNT(*) FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA='information_schema' AND TABLE_NAME='TABLES' AND COLUMN_NAME='TEMPORARY'
            """,
            cancellationToken);

        Assert.Equal(0L, temporaryColumns);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SHOW CREATE TABLE `NativeGraphs`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.StartsWith("CREATE TEMPORARY TABLE", reader.GetString(1), StringComparison.OrdinalIgnoreCase);
        Assert.False(await reader.ReadAsync(cancellationToken));

        return null;
    }

    private static async Task<string> DecoyCatalogAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            SELECT TABLE_NAME FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeNodes' AND TABLE_TYPE = 'BASE TABLE' AND
            ENGINE = 'InnoDB'{{
                (MySqlTestSessionFacts.IsMariaDb(context)
                    ? " AND TEMPORARY = 'N'"
                    : "")
            }}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The actual permanent InnoDB decoy table was not observed.");
        }

        var name = reader.GetString(0);

        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The actual decoy catalog returned another physical object.");
        }

        return name;
    }

    private static DataTable PermanentCatalog(
        string database
    )
    {
        var table = new DataTable();
        table.Columns.Add("TABLE_SCHEMA", typeof(string));
        table.Columns.Add("TABLE_NAME", typeof(string));
        table.Columns.Add("TABLE_TYPE", typeof(string));
        table.Columns.Add("TEMPORARY", typeof(string));
        table.Columns.Add("ENGINE", typeof(string));
        table.Rows.Add(database, "NativeGraphs", "BASE TABLE", "N", "InnoDB");

        return table;
    }

    private static DataTable TransactionalCatalog()
    {
        var table = new DataTable();
        table.Columns.Add("Ordinal", typeof(int));
        table.Columns.Add("ENGINE", typeof(string));
        table.Rows.Add(0, "InnoDB");

        return table;
    }

    private static DataTable ColumnCatalog()
    {
        var table = new DataTable();
        table.Columns.Add("positionId", typeof(int));
        table.Columns.Add("COLUMN_TYPE", typeof(string));
        table.Columns.Add("DATA_TYPE", typeof(string));
        table.Columns.Add("IS_NULLABLE", typeof(string));
        table.Columns.Add("CHARACTER_SET_NAME", typeof(string));
        table.Columns.Add("COLLATION_NAME", typeof(string));
        table.Columns.Add("CHARACTER_MAXIMUM_LENGTH", typeof(long));
        table.Columns.Add("NUMERIC_PRECISION", typeof(int));
        table.Columns.Add("NUMERIC_SCALE", typeof(int));
        table.Columns.Add("DATETIME_PRECISION", typeof(int));
        table.Rows.Add(
            0,
            "bigint(20)",
            "bigint",
            "NO",
            DBNull.Value,
            DBNull.Value,
            DBNull.Value,
            19,
            0,
            DBNull.Value);

        return table;
    }

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Replaces only the selected target authority while genuine runtime facts remain untouched.</summary>
    private sealed class DirectCatalogSubstitution : DbCommandInterceptor
    {
        private readonly string _catalogKind;
        private readonly DataTable _data;

        public DirectCatalogSubstitution(
            string catalogKind,
            DataTable data
        )
        {
            _catalogKind = catalogKind;
            _data = data;
        }

        internal int Substitutions { get; private set; }
        internal DataTableReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            var prefix = _catalogKind is "table"
                ? "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, "
                : "SELECT r.positionId, c.COLUMN_TYPE, ";

            if (command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                Substitutions++;
                Reader = _data.CreateDataReader();

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(Reader));
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Redirects existing catalog parameters while retaining genuine native SQL and result readers.</summary>
    private sealed class CatalogRedirect : DbCommandInterceptor
    {
        internal int EngineRedirects { get; private set; }
        internal int TableRedirects { get; private set; }
        internal DbDataReader? EngineReader { get; private set; }
        internal DbDataReader? TableReader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("SELECT requested.Ordinal, actual.ENGINE ", StringComparison.Ordinal))
            {
                command.Parameters["@t0"].Value = "NativeNodes";
                EngineRedirects++;
            }
            else if (command.CommandText.StartsWith(
                "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, ",
                StringComparison.Ordinal))
            {
                command.Parameters["@table"].Value = "NativeNodes";
                TableRedirects++;
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("SELECT requested.Ordinal, actual.ENGINE ", StringComparison.Ordinal))
            {
                EngineReader = result;
            }
            else if (command.CommandText.StartsWith(
                "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, ",
                StringComparison.Ordinal))
            {
                TableReader = result;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Substitutes only catalog facts; actual table access and its driver reader stay untouched.</summary>
    private sealed class CatalogSubstitution : DbCommandInterceptor
    {
        private readonly DataTable _engines;
        private readonly DataTable _tables;

        public CatalogSubstitution(
            DataTable tables,
            DataTable engines
        )
        {
            _tables = tables;
            _engines = engines;
        }

        internal int TableSubstitutions { get; private set; }
        internal int EngineSubstitutions { get; private set; }
        internal DataTableReader? TableReader { get; private set; }
        internal DataTableReader? EngineReader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith(
                "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, ",
                StringComparison.Ordinal))
            {
                TableSubstitutions++;
                TableReader = _tables.CreateDataReader();

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(TableReader));
            }

            // WHY: The earlier engine baseline otherwise rejects duplicate catalog rows first.
            // This independent substitution makes the actual post-lock table proof the test target.
            if (command.CommandText.StartsWith("SELECT requested.Ordinal, actual.ENGINE ", StringComparison.Ordinal))
            {
                EngineSubstitutions++;
                EngineReader = _engines.CreateDataReader();

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(EngineReader));
            }

            return ValueTask.FromResult(result);
        }
    }
}
