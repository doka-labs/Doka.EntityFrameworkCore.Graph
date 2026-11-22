namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies complete native finite domains through the productive catalog observation owner.</summary>
public sealed class GraphFiniteColumnObservationTests
{
    private static readonly int[] s_expectedInt11421143 = [1142, 1143];
    private static readonly long[] s_expectedLong702L = [702L];
    private static readonly long[] s_expectedLong701L = [701L];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphFiniteColumnObservationTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets both DDL modes, finite kinds and domains crossing the ENUM/SET storage boundaries.</summary>
    public static TheoryData<string, string, bool> Domains
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var profile in new[] { "enum", "set", "enum257", "set64" })
                {
                    data.Add(targets[index].Alias, profile, false);
                    data.Add(targets[index].Alias, profile, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets nonauthoritative Host reader controls and actual original-owner cleanup failures.</summary>
    public static TheoryData<string, bool, string> Failures
    {
        get
        {
            var data = new TheoryData<string, bool, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var schedule in new[] { "read", "cancel", "truncated", "cleanup" })
                {
                    data.Add(targets[index].Alias, false, schedule);
                    data.Add(targets[index].Alias, true, schedule);
                }
            }

            return data;
        }
    }

    /// <summary>Gets both actual cleanup owners for cancellation of the provided operation token.</summary>
    public static TheoryData<string, bool> CancellationOwners
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, false);
                data.Add(targets[index].Alias, true);
            }

            return data;
        }
    }

    /// <summary>Gets nonbase objects exposed by each native catalog's actual observation capability.</summary>
    public static TheoryData<string, string> ResolvedObjects
    {
        get
        {
            var data = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index].ServerVersion >= new Version(11, 4))
                {
                    data.Add(targets[index].Alias, "temporary");
                }

                data.Add(targets[index].Alias, "view");
            }

            return data;
        }
    }

    /// <summary>Gets the explicitly qualified modern native temporary-inventory profiles.</summary>
    public static TheoryData<string> ModernCatalogTargets
    {
        get
        {
            var data = new TheoryData<string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index].ServerVersion >= new Version(11, 4))
                {
                    data.Add(targets[index].Alias);
                }
            }

            return data;
        }
    }

    /// <summary>Gets native least-privilege table and column SELECT profiles without extra SHOW grants.</summary>
    public static TheoryData<string, bool> SelectGrantCases
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, true);
                data.Add(targets[index].Alias, false);
            }

            return data;
        }
    }

    /// <summary>Reuses one actual table qualification and revokes its facts at compensation and scope close.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ConsumeProtectionAsync_RepeatedProtectedTableQualification_IsScopedAndRevokedByCompensation(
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

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var table = new MySqlGraphMutationTable(
            context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual mapped instance table is absent."),
            context.GetService<ISqlGenerationHelper>());

        var primary = new InvalidOperationException("End the qualified table scope through actual compensation.");
        using var observation = database.Probe.Observe();

        // Act
        await ConsumeProtectionAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        var before = database.Probe.Commands.Count(IsActualTableCatalog);
        await scope.CompensateAsync(primary, cancellationToken);
        var compensated = await Record.ExceptionAsync(async () =>
            await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken));

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (var closed = await Record.ExceptionAsync(async () =>); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var closed = await Record.ExceptionAsync(async () =>
            await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken));

        var after = database.Probe.Commands.Count(IsActualTableCatalog);

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(before, after);
        Assert.NotNull(compensated);
        Assert.NotNull(closed);
        Assert.True(boundary.MarkerCreated);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Qualifies native protection with ordinary SELECT and no additional SHOW requirement.</summary>
    [Theory]
    [MemberData(nameof(SelectGrantCases))]
    public async Task ExecuteReaderAsync_ActualTableQualification_PreservesTableAndColumnOnlySELECTGrants(
        string target,
        bool columnOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await CreateAsync(target, "enum", false, null, cancellationToken);
        await using var account = await SelectAccount.CreateAsync(owned, columnOnly, cancellationToken);
        await using var context = owned.Database.CreateContext();
        context.Database.SetConnectionString(account.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var show = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        show.Transaction = host.GetDbTransaction();
        show.CommandText = "SHOW CREATE TABLE `NativeGraphs`";
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var boundary = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var table = new MySqlGraphMutationTable(
            context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual mapped instance table is absent."),
            context.GetService<ISqlGenerationHelper>());

        using var observation = owned.Database.Probe.Observe();

        // Act
        var denied = await Record.ExceptionAsync(async () =>
        {
            await using var reader = await show.ExecuteReaderAsync(cancellationToken);

            do
            {
                while (await reader.ReadAsync(cancellationToken)) { }
            } while (await reader.NextResultAsync(cancellationToken));
        });

        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ConsumeProtectionAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        var commands = owned.Database.Probe.Commands.ToArray();
        await scope.CompleteAsync(cancellationToken);

        // Assert
        if (columnOnly)
        {
            Assert.Contains(
                Assert.IsType<MySqlException>(denied)
                    .Number,
                s_expectedInt11421143);
        }
        else
        {
            Assert.Null(denied);
        }

        Assert.True(boundary.MarkerCreated);
        Assert.Single(commands, IsActualTableCatalog);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("SHOW CREATE ", StringComparison.Ordinal));
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Distinguishes legacy catalog visibility from actual same-session temporary name resolution.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateCommand_NativeCatalogInventory_DoesNotReplaceTheHostNoShadowPrecondition(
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

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (701)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var mariaDb = session.RuntimeFacts.IsMariaDb;
        var legacy = session.RuntimeFacts.VersionText.StartsWith("10.11.", StringComparison.Ordinal);
        var inventory = mariaDb && !legacy;
        var catalog = new List<(string Kind, string? Temporary, string? Engine)>();

        // Act
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.GetDbTransaction();
            command.CommandText = $$"""
                SELECT TABLE_TYPE,{{(mariaDb ? "TEMPORARY" : "NULL")}},ENGINE FROM information_schema.TABLES
                WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='NativeGraphs'
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                catalog.Add(
                    (reader.GetString(0), reader.IsDBNull(1)
                            ? null
                            : reader.GetString(1),
                        reader.IsDBNull(2)
                            ? null
                            : reader.GetString(2)));
            }
        }

        var resolved = await NativeGraphIdsAsync(context, cancellationToken);
        await using var independent = database.CreateContext();
        await independent.Database.OpenConnectionAsync(cancellationToken);
        var permanent = await NativeGraphIdsAsync(independent, cancellationToken);

        // Assert
        Assert.Equal(s_expectedLong702L, resolved);
        Assert.Equal(s_expectedLong701L, permanent);
        Assert.Contains(
            catalog,
            row => row is { Kind: "BASE TABLE", Engine: "InnoDB" }
                && row.Temporary
                == (mariaDb
                    ? "N"
                    : null));

        Assert.Equal(
            inventory
                ? 1
                : 0,
            catalog.Count(row => row.Temporary is "Y"));

        Assert.Equal(
            inventory
                ? 2
                : 1,
            catalog.Count);

        // WHY: This intentionally violates the Host precondition to observe the native limit.
        // It asserts neither Graph admission nor impossible detection on the legacy profile.
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Keeps ordinary scalar qualification on its existing single native catalog command.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_NonfiniteColumns_KeepTheSingleCatalogPathWithoutANewHostTransaction(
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

        await using var context = database.CreateContext();
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, false, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var actual = await MySqlGraphNativeColumnFacts.ReadAsync(
            session,
            [new MySqlGraphNativeColumnFacts.Address(null, "NativeNodes", "Id")],
            cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.Null(
            Assert.Single(actual)
                .FiniteMembers);

        Assert.StartsWith(
            "SELECT r.positionId, c.COLUMN_TYPE,",
            Assert.Single(commands)
                .Sql);

        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects temporary shadows and views whose finite labels equal the mapped base table.</summary>
    [Theory]
    [MemberData(nameof(ResolvedObjects))]
    public async Task ReadAsync_NameResolvedNonbaseObjects_CannotSupplyPermanentFiniteSchemaProof(
        string target,
        string resolvedObject
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await CreateAsync(target, "enum", false, null, cancellationToken);
        var context = owned.Context;

        if (resolvedObject is "temporary")
        {
            // WHY: Native LIKE copies the actual permanent declaration without constructing
            // another finite grammar or interpolating DDL. The session shadow has identical facets.
            await context.Database.ExecuteSqlRawAsync(
                "CREATE TEMPORARY TABLE `FiniteShadow` LIKE `FiniteValues`",
                cancellationToken);

            await context.Database.ExecuteSqlRawAsync(
                "ALTER TABLE `FiniteShadow` RENAME TO `FiniteValues`",
                cancellationToken);
        }
        else
        {
            await context.Database.ExecuteSqlRawAsync(
                "RENAME TABLE `FiniteValues` TO `FiniteStore`",
                cancellationToken);

            await context.Database.ExecuteSqlRawAsync(
                """CREATE VIEW `FiniteValues` AS SELECT `Id`,`Value` FROM `FiniteStore`""",
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = owned.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphNativeColumnFacts.ReadAsync(
                session,
                [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
                cancellationToken));

        var commands = owned.Database.Probe.Commands.ToArray();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("DROP ", StringComparison.Ordinal)
                || command.Sql.StartsWith("CREATE ", StringComparison.Ordinal));

        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    /// <summary>
    /// Retains ordered values, actual Host work and its savepoint through the qualified native finite reader.
    /// </summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task ReadAsync_CompleteNativeMembers_PreserveUnicodeControlsOrdinalsAndHostWork(
        string target,
        string profile,
        bool noBackslashEscapes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stream = new MemberFault(null, null, false, ObserveNativeMember) { Armed = true };
        await using var owned = await CreateAsync(
            target,
            profile,
            noBackslashEscapes,
            profile is "set64"
                ? stream
                : null,
            cancellationToken);

        var context = owned.Context;
        var oracle = await StoredMembersAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await host.CreateSavepointAsync("finite_before", cancellationToken);
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (8)", cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        using var observation = owned.Database.Probe.Observe();
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);

        // Act
        var actual = await MySqlGraphNativeColumnFacts.ReadAsync(
            session,
            [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
            cancellationToken);

        var commands = owned.Database.Probe.Commands.ToArray();

        // WHY: The Act phase deliberately closes session before var ownBefore = await CountGraphsAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();
        var ownBefore = await CountGraphsAsync(context, cancellationToken);
        var otherBefore = await OtherGraphCountAsync(owned.Database, cancellationToken);
        await host.RollbackToSavepointAsync("finite_before", cancellationToken);
        var ownAfter = await CountGraphsAsync(context, cancellationToken);
        await host.ReleaseSavepointAsync("finite_before", cancellationToken);
        var remaining = await StoredMembersAsync(context, cancellationToken);

        // Assert
        var column = Assert.Single(actual);
        Assert.Equal(owned.Labels, oracle);
        Assert.Equal(oracle, column.FiniteMembers);
        Assert.Equal(oracle, remaining);
        Assert.True(MySqlGraphNativeColumnFacts.MatchesMappedColumn(column, owned.ValueProperty, false));
        Assert.Equal("utf8mb4", column.CharacterSet);
        Assert.Equal("utf8mb4_unicode_ci", column.Collation);
        Assert.Equal(2, ownBefore);
        Assert.Equal(0, otherBefore);
        Assert.Equal(1, ownAfter);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Single(commands, command => IsFiniteObservation(command.Sql));
        Assert.Single(
            commands,
            command => command.Sql.StartsWith(
                    "SELECT SQL_NO_CACHE 1 FROM ",
                    StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT 1 FROM `FiniteValues` LIMIT 0", StringComparison.Ordinal));

        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    /// <summary>Blocks actual ALTER of the complete member count while the native observation is valid.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ActualTableMetadataLock_BlocksDomainAlterUntilTheHostBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await CreateAsync(target, "enum", false, null, cancellationToken);
        var context = owned.Context;
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TABLE `FiniteOther` (`Id` INT NOT NULL PRIMARY KEY) ENGINE=InnoDB",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var writerContext = owned.Database.CreateContext();
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await using var alter = writer.CreateCommand();

        // WHY: MDL uses lock_wait_timeout; the InnoDB row-lock timeout cannot qualify a table metadata guard.
        alter.CommandText = "SET SESSION lock_wait_timeout = 1";
        await alter.ExecuteNonQueryAsync(cancellationToken);
        var declaration = Declaration(
            owned
                .Labels
                .Concat(["appended"])
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            false,
            false);

        // Act
        var observed = await MySqlGraphNativeColumnFacts.ReadAsync(
            session,
            [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
            cancellationToken);

        alter.CommandText = "ALTER TABLE `FiniteOther` ADD `Independent` INT NULL";
        var independent = await alter.ExecuteNonQueryAsync(cancellationToken);
        alter.CommandText = $$"""
            ALTER TABLE `FiniteValues` MODIFY `Value` {{declaration}} CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL
            """;

        var blocked = await Record.ExceptionAsync(async () => await alter.ExecuteNonQueryAsync(cancellationToken));

        // WHY: The Act phase deliberately closes session before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();
        await host.RollbackAsync(cancellationToken);
        var changed = await alter.ExecuteNonQueryAsync(cancellationToken);
        await using var afterHost = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var afterSession = await MySqlGraphSession.OpenAsync(
            binding,
            new GraphExecutionScope(binding.QueryOptions, cancellationToken),
            true,
            cancellationToken);

        var after = await MySqlGraphNativeColumnFacts.ReadAsync(
            afterSession,
            [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
            cancellationToken);

        // Assert
        Assert.Equal(
            owned.Labels,
            Assert.Single(observed)
                .FiniteMembers);

        Assert.Equal(0, independent);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(0, changed);
        Assert.Equal(
            owned.Labels.Concat(["appended"]),
            Assert.Single(after)
                .FiniteMembers);

        Assert.False(MySqlGraphNativeColumnFacts.MatchesMappedColumn(after[0], owned.ValueProperty, false));
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    /// <summary>Ignores Host reader substitutions while preserving actual original-owner cleanup failures.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task
        MutationObservationAsync_HostMemberReader_ControlsCannotOverrideNativeValuesOrOriginalOwnerCleanup(
        string target,
        bool mutation,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Exception? primary = schedule switch
        {
            "read" => new InvalidOperationException("Original finite member observation failure."),
            "cancel" => new OperationCanceledException("Original finite member cancellation.", cancellationToken),
            _ => null,
        };

        var cleanup = schedule is "cleanup"
            ? new IOException("Independent native finite reader cleanup failure.")
            : null;

        var interceptor = new MemberFault(primary, cleanup, schedule == "truncated");
        await using var owned = await CreateAsync(target, "enum", false, interceptor, cancellationToken);
        var context = owned.Context;
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        interceptor.Armed = true;

        // Act
        var observed = mutation
            ? await MutationObservationAsync(binding, execution, boundary, cancellationToken, cancellationToken)
            : await ReadObservationAsync(binding, execution, cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        var live = await CountGraphsAsync(context, cancellationToken);

        // Assert
        if (schedule is "cleanup")
        {
            Assert.Same(cleanup, observed.Failure);
            Assert.Null(observed.Columns);
        }
        else
        {
            Assert.Null(observed.Failure);
            Assert.Equal(
                owned.Labels,
                Assert.Single(
                        Assert.IsType<MySqlGraphNativeColumnFacts.Column[]>(
                            observed.Columns))
                    .FiniteMembers);
        }

        var reader = Assert.IsType<MemberFaultReader>(interceptor.Reader);
        Assert.Empty(recorded);
        Assert.Equal(0, reader.ReadCalls);
        Assert.Equal(0, reader.NextResultCalls);
        Assert.False(reader.NativeReadStarted);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.Disposals);
        Assert.Equal(0, live);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    /// <summary>Preserves real provided-token cancellation and independent original-reader disposal failure.</summary>
    [Theory]
    [MemberData(nameof(CancellationOwners))]
    public async Task MutationObservationAsync_ProvidedTokenCancellation_PreservesEachActualCleanupOwner(
        string target,
        bool mutation
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = operation.Token;
        var cleanup = new IOException("Independent original reader cleanup after actual token cancellation.");
        var interceptor = new MemberFault(null, cleanup, false, cancellation: operation);
        await using var owned = await CreateAsync(target, "enum", false, interceptor, cleanupCancellationToken);
        var context = owned.Context;
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cleanupCancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        interceptor.Armed = true;

        // Act
        var observed = mutation
            ? await MutationObservationAsync(binding, execution, boundary, cancellationToken, cleanupCancellationToken)
            : await ReadObservationAsync(binding, execution, cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        var live = await CountGraphsAsync(context, cleanupCancellationToken);

        // Assert
        Assert.True(operation.IsCancellationRequested);
        Assert.Null(observed.Columns);

        if (mutation)
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(observed.Failure, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanup, Assert.Single(recorded));
            Assert.Same(observed.Failure, boundary.PrimaryFailure);
        }
        else
        {
            var combined = Assert.IsType<AggregateException>(observed.Failure);
            Assert.Equal(2, combined.InnerExceptions.Count);
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(combined.InnerExceptions[0], exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanup, combined.InnerExceptions[1]);
            Assert.Empty(recorded);
        }

        var reader = Assert.IsType<MemberFaultReader>(interceptor.Reader);
        Assert.Equal(0, reader.ReadCalls);
        Assert.Equal(0, reader.NextResultCalls);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.Disposals);
        Assert.Equal(0, live);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    private async Task<FiniteFixture> CreateAsync(
        string target,
        string profile,
        bool noBackslashEscapes,
        IInterceptor? interceptor,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);

        try
        {
            var labels = Labels(profile);
            var set = profile.StartsWith("set", StringComparison.Ordinal);
            var declaration = Declaration(labels, set, noBackslashEscapes);
            var options = new DbContextOptionsBuilder<NativeContext>();
            database.ConfigureOptions(options, pooling: false, reset: true);

            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            var context = new NativeContext(options.Options)
            {
                Configuration = model =>
                {
                    NativeGraphDefinitions.ConfigureScalar(model);
                    model
                        .Entity<FiniteValue>()
                        .ToTable("FiniteValues")
                        .UseStorageEngine("InnoDB")
                        .HasKey(row => row.Id);

                    model
                        .Entity<FiniteValue>()
                        .Property(row => row.Id)
                        .ValueGeneratedNever();

                    model
                        .Entity<FiniteValue>()
                        .Property(row => row.Value)
                        .HasColumnType(declaration)
                        .UseCollation("utf8mb4_unicode_ci")
                        .IsRequired();
                },
                EngineVersion = database.Target.ServerVersion,
            };

            database.TrackContext(context);
            var transport = new MySqlConnectionStringBuilder(
                context.Database.GetDbConnection()
                    .ConnectionString)
            {
                NoBackslashEscapes = noBackslashEscapes,
                IgnorePrepare = false,
            };

            context.Database.SetConnectionString(transport.ConnectionString);
            await context.Database.OpenConnectionAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync(
                "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')",
                cancellationToken);

            var mode = noBackslashEscapes
                ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
                : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

            await context.Database.ExecuteSqlRawAsync(mode, cancellationToken);
            await context.Database.EnsureCreatedAsync(cancellationToken);
            await using var insert = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            insert.CommandText = "INSERT INTO `FiniteValues` (`Id`,`Value`) VALUES (@id,@member)";
            var id = insert.CreateParameter();
            id.ParameterName = "@id";
            id.DbType = DbType.Int32;
            var member = insert.CreateParameter();
            member.ParameterName = "@member";
            member.DbType = DbType.UInt64;
            insert.Parameters.Add(id);
            insert.Parameters.Add(member);
            await insert.PrepareAsync(cancellationToken);

            for (var index = 0; index < labels.Length; index++)
            {
                // WHY: Numeric assignment establishes actual native ordinals independently
                // of model-DDL decoding and avoids the textual ambiguity of the empty SET member.
                id.Value = index + 1;
                member.Value = set
                    ? 1UL << index
                    : (ulong)(index + 1);

                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            var property = context
                    .Model
                    .FindEntityType(typeof(FiniteValue))
                    ?.FindProperty(nameof(FiniteValue.Value))
                ?? throw new InvalidOperationException("The actual finite fixture property is absent.");

            return new FiniteFixture(database, context, property, labels);
        }
        catch (Exception failure)
        {
            var actual = await GraphReadCleanup.CaptureAsync(database, failure);
            GraphReadCleanup.Throw(actual);

            throw;
        }
    }

    private static string[] Labels(
        string profile
    )
    {
        if (profile is "enum257" or "set64")
        {
            var labels = new string[profile is "set64"
                ? 64
                : 257];

            for (var index = 0; index < labels.Length - 1; index++)
            {
                labels[index] = "member" + index.ToString("D3", CultureInfo.InvariantCulture);
            }

            labels[^1] = "\U0001F600";

            return labels;
        }

        return ["plain", "\U0001F600", "quote'back\\slash", "", "nul\0line\n\r\t\b\u001A"];
    }

    private static string Declaration(
        string[] labels,
        bool set,
        bool noBackslashEscapes
    )
    {
        var members = new string[labels.Length];

        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index]
                .Replace("'", "''", StringComparison.Ordinal);

            members[index] = $$"""
                '{{
                    (noBackslashEscapes
                        ? label
                        : label
                            .Replace("\\", "\\\\", StringComparison.Ordinal)
                            .Replace("\0", "\\0", StringComparison.Ordinal)
                            .Replace("\n", "\\n", StringComparison.Ordinal)
                            .Replace("\r", "\\r", StringComparison.Ordinal)
                            .Replace("\t", "\\t", StringComparison.Ordinal)
                            .Replace("\b", "\\b", StringComparison.Ordinal)
                            .Replace("\u001A", "\\Z", StringComparison.Ordinal))
                }}'
                """;
        }

        return $$"""{{(set ? "set(" : "enum(")}}{{string.Join(",", members)}})""";
    }

    private static async Task<(MySqlGraphNativeColumnFacts.Column[]? Columns, Exception? Failure)>
        MutationObservationAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            MySqlGraphMutationBoundary boundary,
            CancellationToken cancellationToken,
            CancellationToken cleanupCancellationToken
        )
    {
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        MySqlGraphNativeColumnFacts.Column[]? columns = null;
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphNativeColumnFacts.ReadAsync(
                scope,
                [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
                cancellationToken);
        });

        if (failure is null)
        {
            await scope.CompleteAsync(cleanupCancellationToken);
        }
        else
        {
            await scope.CompensateAsync(failure, cleanupCancellationToken);
        }

        return (columns, failure);
    }

    private static async Task<(MySqlGraphNativeColumnFacts.Column[]? Columns, Exception? Failure)>
        ReadObservationAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
    {
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        MySqlGraphNativeColumnFacts.Column[]? columns = null;
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphNativeColumnFacts.ReadAsync(
                session,
                [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
                cancellationToken);
        });

        return (columns, failure);
    }

    private static async Task<string[]> StoredMembersAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT `Value` FROM `FiniteValues` ORDER BY `Id`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<string>();

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static async Task<int> CountGraphsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT COUNT(*) FROM `NativeGraphs`";

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<int> OtherGraphCountAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        return await CountGraphsAsync(context, cancellationToken);
    }

    private static async Task<long[]> NativeGraphIdsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT `Id` FROM `NativeGraphs` ORDER BY `Id`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<long>();

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetInt64(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static bool IsActualTableCatalog(
        NativeCommandObservation command
    ) => command.Sql.StartsWith(
        "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, ",
        StringComparison.Ordinal);

    private static bool IsFiniteObservation(
        string sql
    ) => sql.StartsWith(
            "BEGIN NOT ATOMIC DECLARE v TYPE OF ",
            StringComparison.Ordinal)
        || sql.StartsWith("SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),", StringComparison.Ordinal);

    private static async Task ConsumeProtectionAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            scope,
            table,
            [table.Property(nameof(NativeGraphInstance.Id))],
            new Dictionary<IProperty, object?>(),
            null,
            MySqlGraphWriterLock.Share,
            cancellationToken);

        while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
        {
            _ = read.Reader.DbDataReader.GetInt64(0);
        }

        // WHY: Release read before the following parent proof/frame finalization (await
        // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await read.DisposeAsync();
        await read.CompleteAsync(cancellationToken);
    }

    private void ObserveNativeMember(
        DbDataReader data
    )
    {
        if (data.FieldCount == 6)
        {
            // WHY: Preserve the real SET64 protocol before the normative consumer rejects a row.
            // The controlled fixture fields contain no Host payload or connection information.
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        phase = "actual-native-member",
                        ordinal = data.GetValue(0),
                        number = data.GetValue(1),
                        hex = data.GetValue(2),
                        charset = data.GetValue(3),
                        collation = data.GetValue(4),
                        targetHex = data.GetValue(5),
                    }));
        }
    }

    private sealed record FiniteFixture(
        NativeDatabase Database,
        NativeContext Context,
        IProperty ValueProperty,
        string[] Labels
    ) : IAsyncDisposable
    {
        /// <inheritdoc />
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    /// <summary>Owns one generated test account and only its grants within this isolated database.</summary>
    private sealed class SelectAccount
        : IAsyncDisposable
    {
        private readonly string _account;
        private readonly DbContext _administrator;

        public SelectAccount(
            DbContext administrator,
            string account,
            string connectionString
        )
        {
            _administrator = administrator;
            _account = account;
            ConnectionString = connectionString;
        }

        internal string ConnectionString { get; }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await using var command = _administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""DROP USER {{_account}}""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<SelectAccount> CreateAsync(
            FiniteFixture owned,
            bool columnOnly,
            CancellationToken cancellationToken
        )
        {
            var administrator = owned.Context;
            var name = GraphFixtureIdentifier.AccountName("meta");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var text = administrator
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw new InvalidOperationException("The actual provider text literal mapping is absent.");

            var account = $$"""{{text.GenerateSqlLiteral(name)}}@'%'""";
            await using var command = administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""CREATE USER {{account}} IDENTIFIED BY @password""";
            var secret = command.CreateParameter();
            secret.ParameterName = "@password";
            secret.DbType = DbType.String;
            secret.Value = password;
            command.Parameters.Add(secret);
            await command.ExecuteNonQueryAsync(cancellationToken);

            try
            {
                command.Parameters.Clear();
                var sql = administrator.GetService<ISqlGenerationHelper>();
                command.CommandText = $$"""
                    {{(columnOnly ? "GRANT SELECT (`Id`) ON " : "GRANT SELECT ON ")}}{{
                        sql.DelimitIdentifier("NativeGraphs", owned.Database.Name)
                    }} TO {{account}}
                    """;

                await command.ExecuteNonQueryAsync(cancellationToken);
                var transport = new MySqlConnectionStringBuilder(
                    administrator.Database.GetDbConnection()
                        .ConnectionString)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                };

                return new SelectAccount(administrator, account, transport.ConnectionString);
            }
            catch (Exception failure)
            {
                command.Parameters.Clear();
                command.CommandText = $$"""DROP USER {{account}}""";
                var cleanup = await Record.ExceptionAsync(async () =>
                    await command.ExecuteNonQueryAsync(CancellationToken.None));

                if (cleanup is not null)
                {
                    throw new AggregateException(failure, cleanup);
                }

                throw;
            }
        }
    }

    /// <summary>Stores numeric-or-text finite data independently of graph entity materialization.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FiniteValue
    {
        /// <summary>Gets or sets the actual fixture's physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets its finite native data.</summary>
        public string Value { get; set; } = string.Empty;
    }

    private sealed class MemberFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly Exception? _cleanup;
        private readonly Action<DbDataReader>? _observe;
        private readonly Exception? _primary;
        private readonly bool _truncated;

        public MemberFault(
            Exception? primary,
            Exception? cleanup,
            bool truncated,
            Action<DbDataReader>? observe = null,
            CancellationTokenSource? cancellation = null
        )
        {
            _primary = primary;
            _cleanup = cleanup;
            _truncated = truncated;
            _observe = observe;
            _cancellation = cancellation;
        }

        internal bool Armed { get; set; }
        internal MemberFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken
        )
        {
            if (Armed
                && Reader is null
                && IsFiniteObservation(command.CommandText))
            {
                Reader = new MemberFaultReader(result, _primary, _cleanup, _truncated, _observe);

                // WHY: Cancel the token actually supplied to the native consumer after real
                // execution. A managed wrapper throwing an OCE supplies no cancellation evidence.
                _cancellation?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Faults only after a genuine native read and always disposes the original stream first.</summary>
    private sealed class MemberFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception? _cleanup;
        private readonly Action<DbDataReader>? _observe;
        private readonly Exception? _primary;
        private readonly bool _truncated;

        public MemberFaultReader(
            DbDataReader inner,
            Exception? primary,
            Exception? cleanup,
            bool truncated,
            Action<DbDataReader>? observe
        )
            : base(inner)
        {
            _primary = primary;
            _cleanup = cleanup;
            _truncated = truncated;
            _observe = observe;
        }

        internal bool NativeReadStarted { get; private set; }
        internal bool InnerDisposed { get; private set; }
        internal int Disposals { get; private set; }
        internal int ReadCalls { get; private set; }
        internal int NextResultCalls { get; private set; }

        /// <inheritdoc />
        public override int Depth => Inner.Depth;

        /// <inheritdoc />
        public override int FieldCount => Inner.FieldCount;

        /// <inheritdoc />
        public override bool HasRows => Inner.HasRows;

        /// <inheritdoc />
        public override bool IsClosed => Inner.IsClosed;

        /// <inheritdoc />
        public override int RecordsAffected => Inner.RecordsAffected;

        /// <inheritdoc />
        public override object this[
            int ordinal
        ] => Inner[ordinal];

        /// <inheritdoc />
        public override object this[
            string name
        ] => Inner[name];

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        /// <inheritdoc />
        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        /// <inheritdoc />
        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        /// <inheritdoc />
        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        /// <inheritdoc />
        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        /// <inheritdoc />
        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        /// <inheritdoc />
        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        /// <inheritdoc />
        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        /// <inheritdoc />
        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        /// <inheritdoc />
        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        /// <inheritdoc />
        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        /// <inheritdoc />
        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        /// <inheritdoc />
        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        /// <inheritdoc />
        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        /// <inheritdoc />
        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        /// <inheritdoc />
        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        /// <inheritdoc />
        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        /// <inheritdoc />
        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        /// <inheritdoc />
        public override bool NextResult() => Inner.NextResult();

        /// <inheritdoc />
        public override async Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        )
        {
            NextResultCalls++;

            return !_truncated && await Inner.NextResultAsync(cancellationToken);
        }

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => Inner.Read();

        /// <inheritdoc />
        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ReadCalls++;
            var result = await Inner.ReadAsync(cancellationToken);
            NativeReadStarted = true;

            if (result)
            {
                _observe?.Invoke(Inner);
            }

            if (_primary is not null)
            {
                throw _primary;
            }

            return result;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            Disposals++;
            await Inner.DisposeAsync();
            InnerDisposed = true;

            if (_cleanup is not null)
            {
                throw _cleanup;
            }
        }
    }
}
