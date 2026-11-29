namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Rejects substituted catalog results before they can certify native table protection.</summary>
public sealed class GraphNativeMetadataOriginTests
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

    /// <summary>Rejects substituted engine authority before producing locking readers or later table proof.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_SuppressedCatalog_CannotCertifyAnActualTemporaryShadowOrAdmitEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        using var catalog = PermanentCatalog(database.Name);
        using var engines = TransactionalCatalog();
        var substitution = new CatalogSubstitution(catalog, engines);
        await using var context = database.CreateContext(interceptor: substitution);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TABLE `MetadataHostState` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        // WHY: The controlled declaration creates the actual same-name shadow before the
        // Graph scope, without an ALTER, a transient namespace change or implicit Host commit.
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `MetadataHostState` (`Id`) VALUES (7)",
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is not mapped.");

        var nativeFacts = await scope.GetRuntimeFactsAsync(cancellationToken);
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var key = table.Property(nameof(NativeGraphInstance.Id));
        MySqlDataReader? actualLockReader = null;
        var observedKey = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                [key],
                new Dictionary<IProperty, object?> { [key] = 702L },
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            actualLockReader = read.Reader.DbDataReader as MySqlDataReader;

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                observedKey = read.Reader.DbDataReader.GetInt64(0);
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        });

        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (703)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();

        // WHY: Close the formerly admitted control as well as the corrected rejection. The
        // expected failure below must describe false qualification, rather than fixture cleanup.
        await scope.CompensateAsync(
            rejection ?? new InvalidOperationException("Close substituted metadata proof."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var hostRows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var hostRows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MetadataHostState` WHERE `Id` = 7",
            cancellationToken);

        var effectRows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 703",
            cancellationToken);

        var nativeActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        await using var independent = database.CreateContext();
        await independent.Database.OpenConnectionAsync(cancellationToken);
        var committedHostRows = await ScalarAsync(
            independent,
            "SELECT COUNT(*) FROM `MetadataHostState` WHERE `Id` = 7",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);

        // WHY: Runtime engine facts are native authority too. Their rejection must precede
        // the locking read rather than fabricate another reader merely to reach a later guard.
        Assert.Equal(0L, observedKey);
        Assert.Null(actualLockReader);
        Assert.Equal(0, substitution.TableSubstitutions);
        Assert.Equal(1, substitution.EngineSubstitutions);
        Assert.Null(substitution.TableReader);
        Assert.True(substitution.EngineReader?.IsClosed);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.IsType<GraphMutationRejectedException>(effect);
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.MarkerCreated);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(1L, hostRows);
        Assert.Equal(0L, committedHostRows);
        Assert.Equal(0L, effectRows);
        Assert.True(nativeActive);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects genuine catalog rows redirected to another physical table by Host parameters.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_RedirectedNativeCatalogParameters_CannotCertifyAnotherActualTable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var redirect = new CatalogRedirect();
        await using var context = database.CreateContext(interceptor: redirect);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        var decoyName = await DecoyCatalogAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is not mapped.");

        var nativeFacts = await scope.GetRuntimeFactsAsync(cancellationToken);
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var key = table.Property(nameof(NativeGraphInstance.Id));
        MySqlDataReader? actualLockReader = null;
        var observedKey = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                [key],
                new Dictionary<IProperty, object?> { [key] = 702L },
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            actualLockReader = read.Reader.DbDataReader as MySqlDataReader;

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                observedKey = read.Reader.DbDataReader.GetInt64(0);
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        });

        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (703)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        await scope.CompensateAsync(
            rejection ?? new InvalidOperationException("Close redirected metadata proof."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 703",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);
        Assert.Equal("NativeNodes", decoyName);
        Assert.Equal(0L, observedKey);
        Assert.Null(actualLockReader);
        Assert.Equal(1, redirect.EngineRedirects);
        Assert.Equal(0, redirect.TableRedirects);

        // WHY: Final provider-bound parameter validation rejects the redirected engine request
        // before native dispatch. Neither its driver result nor a later table read may exist.
        Assert.Null(redirect.EngineReader);
        Assert.Null(redirect.TableReader);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.IsType<GraphMutationRejectedException>(effect);
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.MarkerCreated);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(0L, remaining);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Exercises target catalog origin directly after genuine runtime and retained metadata reading.</summary>
    [Theory]
    [MemberData(nameof(DirectCatalogs))]
    public async Task RequirePermanentTableAsync_DirectReadOwner_RejectsSuppressedTableOrColumnCatalog(
        string target,
        string catalogKind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        using var synthetic = catalogKind is "table"
            ? PermanentCatalog(database.Name)
            : ColumnCatalog();

        var substitution = new DirectCatalogSubstitution(catalogKind, synthetic);
        await using var context = database.CreateContext(interceptor: substitution);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        await using (var guard = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            guard.Transaction = host.GetDbTransaction();
            guard.CommandText = "SELECT 1 FROM `NativeGraphs` LIMIT 0";
            await using var reader = await guard.ExecuteReaderAsync(cancellationToken);

            do
            {
                while (await reader.ReadAsync(cancellationToken)) { }
            } while (await reader.NextResultAsync(cancellationToken));
        }

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var nativeFacts = session.RuntimeFacts;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            if (catalogKind is "table")
            {
                await MySqlGraphNativeTableFacts.RequirePermanentTableAsync(
                    new MySqlGraphNativeMetadataReader(session),
                    StoreObjectIdentifier.Table("NativeGraphs"),
                    cancellationToken);
            }
            else
            {
                await MySqlGraphNativeColumnFacts.ReadAsync(
                    session,
                    [new MySqlGraphNativeColumnFacts.Address(null, "NativeGraphs", "Id")],
                    cancellationToken);
            }
        });

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);
        Assert.Equal(1, substitution.Substitutions);
        Assert.True(
            Assert.IsType<DataTableReader>(substitution.Reader)
                .IsClosed);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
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
