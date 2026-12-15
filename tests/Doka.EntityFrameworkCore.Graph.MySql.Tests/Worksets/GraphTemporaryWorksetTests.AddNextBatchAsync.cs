namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    [Theory]
    [MemberData(nameof(BatchSizes))]
    public async Task AddNextBatchAsync_NewIdentityCountsAndCommandGrowth_FollowBoundedNativeBatches(
        string target,
        int count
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

        await SeedLongNodesAsync(
            database,
            Enumerable
                .Range(1, count + 1)
                .Select(value => (long)value),
            cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(1, cancellationToken);
        var seed = await DrainAsync(workset, 64, cancellationToken);
        var keys = Enumerable
            .Range(2, count)
            .Select(value => (long)value)
            .ToArray();

        using var observation = database.Probe.Observe();

        // Act
        var added = await workset.AddNextBatchAsync(keys, cancellationToken);
        var batchCommands = database.Probe.Commands;
        var advanced = await workset.AdvanceAsync(cancellationToken);
        var actual = await DrainAsync(workset, 64, cancellationToken);
        var duplicates = await workset.AddNextBatchAsync(keys, cancellationToken);
        await workset.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 1 }, seed);
        Assert.Equal(count, added);
        Assert.True(advanced);
        Assert.Equal(keys, actual);
        Assert.Equal(0, duplicates);
        Assert.InRange(batchCommands.Count, 1, 8 * ((count + 127) / 128));
        Assert.All(batchCommands, command => Assert.InRange(command.Parameters.Count, 0, 258));
        Assert.DoesNotContain(
            batchCommands,
            command => command.Sql.Contains("EXISTS", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNextBatchAsync_ConvertedTemporaryKeys_DeduplicateUsingActualNativeCaseAndAccentEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Fin"),
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<NativeCode>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(new NativeCode("Caf\u00e9"), cancellationToken);
        var initial = await DrainAsync(workset, 4, cancellationToken);

        // Act
        var added = await workset.AddNextBatchAsync(
            new NativeCode[]
            {
                new("CAFE"), new("Fin"), new("FIN"), new("f\u00edn"),
            },
            cancellationToken);

        var advanced = await workset.AdvanceAsync(cancellationToken);
        var current = await DrainAsync(workset, 4, cancellationToken);
        await workset.DisposeAsync();

        // Assert
        Assert.Equal(new[] { new NativeCode("Caf\u00e9") }, initial);
        Assert.Equal(1, added);
        Assert.True(advanced);
        Assert.Equal(new[] { new NativeCode("Fin") }, current);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNextBatchAsync_ExhaustedInsertionCapacity_CanProveAnExistingDuplicateWithoutAcceptingANewState(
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

        await SeedLongNodesAsync(database, [1, 2], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        var native = (MySqlGraphWorkset<long>)workset;
        await workset.SeedAsync(1, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var duplicateCount = await workset.AddNextBatchAsync(new long[] { 1 }, cancellationToken);
        var error = await Record.ExceptionAsync(async ()
            => await workset.AddNextBatchAsync(new long[] { 2 }, cancellationToken));

        var commandsBeforeCleanup = database.Probe.Commands;
        var retainedRows = await ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*) FROM {{native.VisitedTable}}
            """,
            cancellationToken);

        await workset.DisposeAsync();

        // Assert
        Assert.Equal(0, duplicateCount);
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(1, Convert.ToInt32(retainedRows, CultureInfo.InvariantCulture));
        Assert.DoesNotContain(
            commandsBeforeCleanup,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(command.Sql, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNextBatchAsync_ZeroRoom_UnionProofPreservesLatin1BinaryIdentityForEachUnseenInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureLatin1,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            await seed.SaveChangesAsync(cancellationToken);

            // WHY: The tracker merges these spellings; native parameters preserve the binary identity probe.
            await seed.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `WorkspaceNodes` (`StorageId`,`GraphId`,`Id`)
                VALUES ({1},{7L},{"Case"}),({2},{7L},{"CASE"})
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var originals = await context
            .Set<WorkspaceNode>()
            .Where(row => row.GraphId == 7)
            .Select(row => row.Id)
            .Distinct()
            .OrderBy(value => value)
            .Take(2)
            .ToArrayAsync(cancellationToken);

        var binding = context
            .Graph<WorkspaceGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<string>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        var native = (MySqlGraphWorkset<string>)workset;
        await workset.SeedAsync("Case", cancellationToken);
        var collation = await ScalarAsync(
            context,
            $$"""SELECT COLLATION(`K0`) FROM {{native.VisitedTable}} LIMIT 1""",
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await workset.AddNextBatchAsync(s_caseDistinctInputs, cancellationToken));

        var commands = database.Probe.Commands;
        var rows = await ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{native.VisitedTable}}""", cancellationToken);
        await workset.DisposeAsync();

        // Assert
        Assert.Equal("latin1_bin", Assert.IsType<string>(collation));
        Assert.Equal(s_expectedOrdinalCaseValues, originals.Order(StringComparer.Ordinal));
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Contains(
            commands,
            command => command.Sql.Contains("UNION ALL", StringComparison.Ordinal)
                && command.Parameters.Any(parameter => Equals(parameter.Value, "Case"))
                && command.Parameters.Any(parameter => Equals(parameter.Value, "CASE")));

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(command.Sql, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase));

        Assert.Equal(1, Convert.ToInt32(rows, CultureInfo.InvariantCulture));
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
