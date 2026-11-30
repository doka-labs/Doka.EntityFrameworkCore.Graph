namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphTemporaryWorksetTests
{
    private static readonly string[] s_caseDistinctInputs = ["Case", "CASE"];
    private static readonly string[] s_expectedOrdinalCaseValues = ["CASE", "Case"];
    private static readonly string[] s_expectedStringOperationIdG0Sequence = ["OperationId", "G0", "Sequence"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphTemporaryWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, int> BatchSizes
    {
        get
        {
            var cases = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 1);
                cases.Add(target.Alias, 128);
                cases.Add(target.Alias, 129);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> ResetModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SeedAsync_NativeRounds_PreserveDistinctFrontiersAndRequireClosedPortionsBeforeExchange(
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

        await SeedLongNodesAsync(database, [1, 2, 3, 4], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        List<long[]> rounds = [];
        Exception? activeError;
        using var observation = database.Probe.Observe();

        // Act
        await workset.SeedAsync(1, cancellationToken);
        using (var first = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            rounds.Add(first!.Nodes.ToArray());
            activeError = await Record.ExceptionAsync(async () => await workset.AdvanceAsync(cancellationToken));
        }

        var firstEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        var newFirst = await workset.AddNextBatchAsync(new long[] { 2, 3, 3, 1 }, cancellationToken);
        var next = await workset.AdvanceAsync(cancellationToken);
        rounds.Add(await DrainAsync(workset, 1, cancellationToken));
        var newSecond = await workset.AddNextBatchAsync(new long[] { 3, 4, 4 }, cancellationToken);
        var last = await workset.AdvanceAsync(cancellationToken);
        rounds.Add(await DrainAsync(workset, 2, cancellationToken));
        var complete = await workset.AdvanceAsync(cancellationToken);
        await workset.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 1 }, rounds[0]);
        Assert.IsType<InvalidOperationException>(activeError);
        Assert.Null(firstEnd);
        Assert.Equal(2, newFirst);
        Assert.True(next);
        Assert.Equal(new long[] { 2, 3 }, rounds[1]);
        Assert.Equal(1, newSecond);
        Assert.True(last);
        Assert.Equal(new long[] { 4 }, rounds[2]);
        Assert.False(complete);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.True(command.HasTransaction));
        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(TRUNCATE|ALTER|COMMIT)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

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
            command => command.Sql.Contains(
                "EXISTS",
                StringComparison.OrdinalIgnoreCase));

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
    public async Task CreateAsync_CorrespondingFromSqlReads_KeepOneSQLShapeAcrossSeparateTemporaryOperations(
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

        await SeedLongNodesAsync(database, [11, 22], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        List<NativeCommandObservation> reads = [];
        List<Guid> operationIds = [];
        List<long[]> values = [];

        // Act
        foreach (var key in new long[] { 11, 22 })
        {
            var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
                session,
                GraphInstanceKey.Of(7L),
                cancellationToken);

            var native = (MySqlGraphWorkset<long>)workset;
            operationIds.Add(native.OperationId);
            await workset.SeedAsync(key, cancellationToken);
            using var observation = database.Probe.Observe();
            using (var portion = await workset.ReadCurrentAsync(2, cancellationToken))
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                values.Add(portion!.Nodes.ToArray());
            }

            reads.Add(database.Probe.Commands.Single(command => command.Kind == "reader"));
            await workset.DisposeAsync();
        }

        // Assert
        Assert.Equal(new long[] { 11 }, values[0]);
        Assert.Equal(new long[] { 22 }, values[1]);
        Assert.NotEqual(operationIds[0], operationIds[1]);
        Assert.Equal(reads[0].Sql, reads[1].Sql);
        Assert.Equal(
            reads[0]
                .Parameters
                .Select(parameter => (parameter.Name, parameter.DbType, parameter.NativeType)),
            reads[1]
                .Parameters
                .Select(parameter => (parameter.Name, parameter.DbType, parameter.NativeType)));

        Assert.NotEqual(JsonSerializer.Serialize(reads[0].Parameters), JsonSerializer.Serialize(reads[1].Parameters));
        Assert.All(reads, command => Assert.True(command.HasTransaction));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_Temporary_CreateAndDropDoNotCommitTheHostsPendingSentinel(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 999,
            });

        await context.SaveChangesAsync(cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(1, cancellationToken);
        await workset.DisposeAsync();
        await session.DisposeAsync();
        await using var observer = database.CreateContext();
        var visibleBeforeRollback = await observer
            .Set<NativeNode>()
            .AnyAsync(row => row.Id == 999, cancellationToken);

        var hostStillOwnsTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        await transaction.RollbackAsync(cancellationToken);
        var visibleAfterRollback = await observer
            .Set<NativeNode>()
            .AnyAsync(row => row.Id == 999, cancellationToken);

        // Assert
        Assert.False(visibleBeforeRollback);
        Assert.False(visibleAfterRollback);
        Assert.True(hostStillOwnsTransaction);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE ",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(TRUNCATE|ALTER|COMMIT)\b",
                RegexOptions.IgnoreCase));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_APreexistingTemporaryCollision_IsNeverAdoptedOrDroppedByGraphCleanup(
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

        var interceptor = new CreateBoundaryInterceptor(collision: true);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphTemporaryWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken));

        var graphCommands = database.Probe.Commands;
        object? marker = null;

        if (interceptor.Table is { } collision)
        {
            marker = await ScalarAsync(context, $$"""SELECT Marker FROM {{collision}}""", cancellationToken);
            await ExecuteHostAsync(context, $$"""DROP TEMPORARY TABLE {{collision}}""", cancellationToken);
        }

        // Assert
        Assert.True(interceptor.Triggered);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(failures, failure => failure is MySqlException { Number: 1050 });
        Assert.Contains(
            failures,
            failure => failure is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                }
                && failure.Data["RequiresSessionDiscard"] is true);

        Assert.Equal(777, Convert.ToInt32(marker, CultureInfo.InvariantCulture));
        Assert.DoesNotContain(
            graphCommands,
            command => command.Sql.StartsWith(
                    "DROP TEMPORARY TABLE ",
                    StringComparison.Ordinal)
                && command.Sql.Contains(interceptor.Table!, StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphSessionCleanupTests.CompletionFaults), MemberType = typeof(GraphSessionCleanupTests))]
    public async Task CreateAsync_NativeCompleted_CreateIsOwnedAndCleanedWhenTheHostCompletionCallbackThrows(
        string target,
        bool nativeTimeout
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

        var interceptor = new CreateBoundaryInterceptor(collision: false, nativeTimeout: nativeTimeout);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var originalThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphTemporaryWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken));

        var failedCommands = database.Probe.Commands;
        var table = interceptor.Table;
        var gone = await Record.ExceptionAsync(async () =>
            await ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{table}}""", cancellationToken));

        var next = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        var nextNative = (MySqlGraphWorkset<long>)next;
        var reusedRows = await ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{nextNative.VisitedTable}}""",
            cancellationToken);

        await next.DisposeAsync();

        // Assert
        Assert.IsType<string>(table);
        Assert.True(interceptor.Triggered);
        Assert.Same(interceptor.Failure, error);
        Assert.Equal(0, interceptor.NativeCount);
        Assert.Equal(0L, interceptor.RowsBeforeFailure);

        if (nativeTimeout)
        {
            var timeout = Assert.IsType<MySqlException>(interceptor.Failure);
            Assert.Equal(MySqlErrorCode.CommandTimeoutExpired, timeout.ErrorCode);
            Assert.Equal((int)MySqlErrorCode.CommandTimeoutExpired, timeout.Number);
            Assert.False(timeout.IsTransient);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(interceptor.Failure);
        }

        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(gone)
                .Number);

        Assert.Single(failedCommands, command => command.Sql == $$"""DROP TEMPORARY TABLE {{table}}""");
        Assert.Single(
            failedCommands,
            command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal));

        Assert.Equal(table, nextNative.VisitedTable);
        Assert.Equal(0, Convert.ToInt32(reusedRows, CultureInfo.InvariantCulture));
        Assert.False(nextNative.RequiresHostAbort);
        Assert.False(nextNative.RequiresSessionDiscard);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(originalThread, ((MySqlConnection)context.Database.GetDbConnection()).ServerThread);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ResetModes))]
    public async Task CreateContext_SuccessfulCleanup_LeavesNoTemporaryRolesWhenTheSameNativePoolSessionIsRentedAgain(
        string target,
        bool reset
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

        string table;
        int originalThread;

        // Act
        await using (var first = database.CreateContext(pooling: true, reset: reset))
        {
            await using var transaction = await first.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var binding = first
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding;

            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
            var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
                session,
                GraphInstanceKey.Of(7L),
                cancellationToken);

            table = ((MySqlGraphWorkset<long>)workset).VisitedTable;
            originalThread = ((MySqlConnection)first.Database.GetDbConnection()).ServerThread;
            await workset.SeedAsync(11, cancellationToken);
            await workset.DisposeAsync();
        }

        await using var second = database.CreateContext(pooling: true, reset: reset);
        await second.Database.OpenConnectionAsync(cancellationToken);
        var rerentedThread = ((MySqlConnection)second.Database.GetDbConnection()).ServerThread;

        var error = await Record.ExceptionAsync(async () => await ScalarAsync(
            second,
            $$"""SELECT COUNT(*) FROM {{table}}""",
            cancellationToken));

        await second.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(originalThread, rerentedThread);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CancelAsync_CanceledExecution_StillDropsOwnedTemporaryRolesWithoutCancelingRequiredCleanup(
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

        await SeedLongNodesAsync(database, [11], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            canceled.Token);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, canceled.Token);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            canceled.Token);

        var table = ((MySqlGraphWorkset<long>)workset).VisitedTable;
        await workset.SeedAsync(11, canceled.Token);
        using var observation = database.Probe.Observe();

        // Act
        await canceled.CancelAsync();
        var error = await Record.ExceptionAsync(async () => await workset.ReadCurrentAsync(1, canceled.Token));
        await workset.DisposeAsync();
        var gone = await Record.ExceptionAsync(async () =>
            await ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{table}}""", cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(gone)
                .Number);

        Assert.Equal(
            3,
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE ",
                StringComparison.Ordinal)));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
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
        var error = await Record.ExceptionAsync(async () =>
            await workset.AddNextBatchAsync(new long[] { 2 }, cancellationToken));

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
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(INSERT|UPDATE|DELETE)\b",
                RegexOptions.IgnoreCase));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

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
        var error = await Record.ExceptionAsync(async () =>
            await workset.AddNextBatchAsync(s_caseDistinctInputs, cancellationToken));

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
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(INSERT|UPDATE|DELETE)\b",
                RegexOptions.IgnoreCase));

        Assert.Equal(1, Convert.ToInt32(rows, CultureInfo.InvariantCulture));
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Preserves a fitting Host key through an exact sequence-keyed temporary workspace.</summary>
    /// <param name="target">The selected native database target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_FittingFullHostUtf8Key_UsesSequenceIdentityWhenCompleteHelperPkExceedsBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureWideUtf8,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fullKey = new string('x', 765);
        var suffixKey = new string('x', 764) + "y";
        var caseKey = fullKey.ToUpperInvariant();

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            await seed.SaveChangesAsync(cancellationToken);

            // WHY: The Host tracker folds binary-distinct spellings; native parameters preserve this control.
            await seed.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `WorkspaceNodes` (`StorageId`,`GraphId`,`Id`)
                VALUES ({1},{7L},{fullKey}),({2},{7L},{suffixKey}),({3},{7L},{caseKey})
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<WorkspaceGraph>()
            .InGraph(7)
            .Structural();

        var stored = await scope.ContainsNodeAsync(fullKey, cancellationToken);
        var nativeLength = await ScalarAsync(
            context,
            """
            SELECT CHARACTER_MAXIMUM_LENGTH FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND COLUMN_NAME='Id'
            """,
            cancellationToken);

        var nativeCharset = await ScalarAsync(
            context,
            """
            SELECT CHARACTER_SET_NAME FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND COLUMN_NAME='Id'
            """,
            cancellationToken);

        var fullIdentityIndexes = await ScalarAsync(
            context,
            """
            SELECT COUNT(*) FROM (SELECT INDEX_NAME FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND NON_UNIQUE=0
            GROUP BY INDEX_NAME HAVING GROUP_CONCAT(COLUMN_NAME
            ORDER BY SEQ_IN_INDEX)='GraphId,Id' AND SUM(SUB_PART IS NOT NULL)=0) AS full_identity
            """,
            cancellationToken);

        var nativePrefixes = await ScalarAsync(
            context,
            """
            SELECT COUNT(*) FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND INDEX_NAME<>'PRIMARY' AND
            COLUMN_NAME='Id' AND SUB_PART IS NOT NULL
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(scope.Binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await using var workset = await MySqlGraphTemporaryWorkset<string>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        var native = (MySqlGraphWorkset<string>)workset;
        var indexes = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""SHOW INDEX FROM {{native.VisitedTable}}""",
            [],
            cancellationToken);

        await workset.SeedAsync(fullKey, cancellationToken);
        var added = await workset.AddNextBatchAsync(
            new[] { fullKey, suffixKey, caseKey, suffixKey },
            cancellationToken);

        var initial = await DrainAsync(workset, 2, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);
        var reached = await DrainAsync(workset, 2, cancellationToken);
        var repeated = await workset.AddNextBatchAsync(new[] { fullKey, suffixKey, caseKey }, cancellationToken);
        var rows = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""
            SELECT HEX(`K0`) AS `Key`,CHAR_LENGTH(`K0`) AS `Length` FROM {{native.VisitedTable}}
            WHERE {{native.ScopePredicate()}} ORDER BY `Sequence`
            """,
            native.ScopeParameters(),
            cancellationToken);

        // WHY: Dispose the populated workset before recording cleanup SQL and checking installed/temporary state
        // removal.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();
        var commands = database.Probe.Commands;

        // Assert
        Assert.True(stored);
        Assert.Equal(16384, database.ServerFacts.InnoDbPageSize);
        Assert.Equal(765, Convert.ToInt32(nativeLength, CultureInfo.InvariantCulture));
        Assert.Equal("utf8mb4", Assert.IsType<string>(nativeCharset));
        Assert.True(Convert.ToInt32(fullIdentityIndexes, CultureInfo.InvariantCulture) > 0);
        Assert.Equal(0, Convert.ToInt32(nativePrefixes, CultureInfo.InvariantCulture));
        Assert.True(765L * 4 + sizeof(long) <= 3072);
        Assert.True(765L * 4 + sizeof(long) + 16 > 3072);
        Assert.Equal(
            s_expectedStringOperationIdG0Sequence,
            indexes
                .Where(row => Equals(row["Key_name"], "PRIMARY"))
                .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                .Select(row => (string)row["Column_name"]!));

        Assert.All(indexes, row => Assert.Null(row["Sub_part"]));
        Assert.DoesNotContain(indexes, row => Equals(row["Column_name"], "K0"));
        Assert.Equal(2, added);
        Assert.Equal(new[] { fullKey }, initial);
        Assert.True(advanced);
        Assert.Equal(new[] { suffixKey, caseKey }, reached);
        Assert.Equal(0, repeated);
        Assert.Equal(
            new[] { fullKey, suffixKey, caseKey }.Select(value =>
                Convert.ToHexString(Encoding.UTF8.GetBytes(value))),
            rows.Select(row => (string)row["Key"]!));

        Assert.All(rows, row => Assert.Equal(765, Convert.ToInt32(row["Length"], CultureInfo.InvariantCulture)));
        var creates = commands
            .Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(3, creates.Length);
        Assert.All(creates, command => Assert.Contains("`K0` varchar(765)", command.Sql, StringComparison.Ordinal));
        Assert.Equal(
            3,
            commands.Count(command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE ",
                StringComparison.Ordinal)));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "ON DUPLICATE KEY UPDATE",
                StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigureLatin1(
        ModelBuilder model
    ) => ConfigureWorkspaceStrings(model, 64, "latin1", "latin1_bin");

    private static void ConfigureWideUtf8(
        ModelBuilder model
    ) => ConfigureWorkspaceStrings(model, 765, "utf8mb4", "utf8mb4_bin");

    private static void ConfigureWorkspaceStrings(
        ModelBuilder model,
        int length,
        string characterSet,
        string collation
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceNode>()
            .ToTable("WorkspaceNodes")
            .UseStorageEngine("InnoDB")
            .HasCharSet(characterSet)
            .HasKey(row => row.StorageId);

        model
            .Entity<WorkspaceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceNode>()
            .Property(row => row.Id)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model
            .Entity<WorkspaceEdge>()
            .ToTable("WorkspaceEdges")
            .UseStorageEngine("InnoDB")
            .HasCharSet(characterSet)
            .HasKey(row => row.StorageId);

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.From)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.To)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model.HasGraph<WorkspaceGraph>(graph =>
        {
            graph
                .HasIdentity("native.workspace." + characterSet + "." + length.ToString(CultureInfo.InvariantCulture))
                .IsDirected()
                .IsMultigraph();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<WorkspaceNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<WorkspaceEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.StorageId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    private static async Task SeedLongNodesAsync(
        NativeDatabase database,
        IEnumerable<long> keys,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.AddRange(
            keys.Select(key => new NativeNode
            {
                GraphId = 7,
                Id = key,
            }));

        await seed.SaveChangesAsync(cancellationToken);
    }

    internal static async Task<TNodeKey[]> DrainAsync<TNodeKey>(
        GraphWorkset<TNodeKey> workset,
        int maximum,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
    {
        List<TNodeKey> nodes = [];

        while (true)
        {
            using var portion = await workset.ReadCurrentAsync(maximum, cancellationToken);

            if (portion is null)
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                return nodes.ToArray();
            }

            nodes.AddRange(portion.Nodes);
        }
    }

    internal static async Task<object?> ScalarAsync(
        NativeContext context,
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

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task ExecuteHostAsync(
        NativeContext context,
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
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Declares native string identity with a narrow independent multigraph edge key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceGraph : GraphAccess<long, string, int>;

    /// <summary>A real host population whose physical locator does not inflate its native unique suffix.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceNode : INativeHostEntity
    {
        /// <summary>Gets or sets the narrow physical locator.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete canonical string identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>A real host edge retaining its narrow primary key as independent graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical and canonical edge identity.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete target identity.</summary>
        public string To { get; set; } = string.Empty;
    }

    private sealed class CreateBoundaryInterceptor : DbCommandInterceptor
    {
        private readonly bool _collision;

        internal CreateBoundaryInterceptor(
            bool collision,
            bool nativeTimeout = false
        )
        {
            _collision = collision;
            Failure = NativeCompletionFault.Create(nativeTimeout, "Observed post-CREATE completion failure.");
        }

        internal string? Table { get; private set; }
        internal bool Triggered { get; private set; }
        internal int? NativeCount { get; private set; }
        internal long? RowsBeforeFailure { get; private set; }
        internal Exception Failure { get; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_collision && Select(command))
            {
                await using var host = command.Connection!.CreateCommand();
                host.Transaction = command.Transaction;
                host.CommandText = $$"""CREATE TEMPORARY TABLE {{Table}} (Marker int NOT NULL)""";
                await host.ExecuteNonQueryAsync(cancellationToken);
                host.CommandText = $$"""INSERT INTO {{Table}} VALUES (777)""";
                await host.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_collision
                && Select(command))
            {
                NativeCount = result;
                await using var observed = command.Connection!.CreateCommand();
                observed.Transaction = command.Transaction;
                observed.CommandText = $$"""SELECT COUNT(*) FROM {{Table}}""";
                RowsBeforeFailure = Convert.ToInt64(
                    await observed.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                throw Failure;
            }

            return result;
        }

        private bool Select(
            DbCommand command
        )
        {
            var match = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(command.CommandText);

            if (Triggered || !match.Success)
            {
                return false;
            }

            Table = match.Groups["table"].Value;
            Triggered = true;

            return true;
        }
    }
}
