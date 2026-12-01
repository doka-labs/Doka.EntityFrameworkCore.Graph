namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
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
}
