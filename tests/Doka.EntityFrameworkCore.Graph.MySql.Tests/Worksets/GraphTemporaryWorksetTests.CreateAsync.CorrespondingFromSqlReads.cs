namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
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
}
