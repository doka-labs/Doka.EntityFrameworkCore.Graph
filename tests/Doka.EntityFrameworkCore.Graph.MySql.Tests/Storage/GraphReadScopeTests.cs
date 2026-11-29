namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphReadScopeTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphReadScopeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string, bool> ViewCases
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

    public static TheoryData<string, bool> ReadOnlyStores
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
    [MemberData(nameof(ViewCases))]
    public async Task InspectSupport_AutocommitAndReadCommitted_RejectBeforeDependentNativeWork(
        string target,
        bool readCommitted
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
        await using var transaction = readCommitted
            ? await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 3);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_Executed_OwnWritesAreVisibleWithoutFlushingOrOverlayingPendingTrackerChanges(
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 3,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var executed = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
        };

        context.Add(executed);
        await context.SaveChangesAsync(cancellationToken);
        context.Remove(executed);
        var pending = new NativeEdge
        {
            GraphId = 7,
            FromId = 2,
            ToId = 3,
        };

        context.Add(pending);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var ownWrite = await scope.CanReachAsync(1, 2, cancellationToken);
        var unflushed = await scope.CanReachAsync(1, 3, cancellationToken);
        var executedState = context.Entry(executed)
            .State;

        var pendingState = context.Entry(pending)
            .State;

        // Assert
        Assert.True(ownWrite);
        Assert.False(unflushed);
        Assert.Equal(EntityState.Deleted, executedState);
        Assert.Equal(EntityState.Added, pendingState);
        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(INSERT|UPDATE|DELETE|COMMIT|ROLLBACK)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_RepeatableView_DoesNotCombineOldAbAndAtomicallyReplacedBcEdges(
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 3,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var pinned = database.CreateContext();
        await using var pinnedTransaction = await pinned.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var pinnedScope = pinned
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var firstRead = await pinnedScope.ContainsNodeAsync(1, cancellationToken);

        await using (var writer = database.CreateContext())
        await using (var write = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await writer
                .Set<NativeEdge>()
                .ExecuteDeleteAsync(cancellationToken);

            writer.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 2,
                    ToId = 3,
                });

            await writer.SaveChangesAsync(cancellationToken);
            await write.CommitAsync(cancellationToken);
        }

        await using var fresh = database.CreateContext();
        await using var freshTransaction = await fresh.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var freshScope = fresh
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var oldEdge = await pinnedScope.CanReachAsync(1, 2, cancellationToken);
        var oldRoute = await pinnedScope.CanReachAsync(1, 3, cancellationToken);
        var newEdge = await freshScope.CanReachAsync(2, 3, cancellationToken);
        var newRoute = await freshScope.CanReachAsync(1, 3, cancellationToken);

        // Assert
        Assert.True(firstRead);
        Assert.True(oldEdge);
        Assert.False(oldRoute);
        Assert.True(newEdge);
        Assert.False(newRoute);
        Assert.Same(pinnedTransaction, pinned.Database.CurrentTransaction);
        Assert.Same(freshTransaction, fresh.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ReadOnlyStores))]
    public async Task ExecuteAsync_OneRunningWorksetSearch_KeepsItsViewAfterAdmittingABAndAWriterCommitsBC(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureReadOnlyInstalled
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 3,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        var barrier = new PauseAfterDiscoveredNode();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            .ReachabilityBetween(1, 3);

        using var observation = database.Probe.Observe();

        // Act
        var running = query.ExecuteAsync(cancellationToken);
        var first = await Task
            .WhenAny(running, barrier.Reached)
            .WaitAsync(cancellationToken);

        var paused = ReferenceEquals(first, barrier.Reached);
        var readersAtPause = database.Probe.OpenReaders;
        var transactionAtPause = context.Database.CurrentTransaction;
        long discoveredB = 0;
        long visitedAtPause = 0;
        (long From, long To)[] committedEdges = [];
        var removed = 0;
        Exception? interleavingError = null;

        try
        {
            if (paused)
            {
                discoveredB = Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM {{barrier.VisitedTable}} WHERE `G0` = 7 AND `K0` = 2""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);

                visitedAtPause = Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM {{barrier.VisitedTable}}""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);

                await using (var writer = database.CreateContext())
                await using (var write = await writer.Database.BeginTransactionAsync(cancellationToken))
                {
                    removed = await writer
                        .Set<NativeEdge>()
                        .ExecuteDeleteAsync(cancellationToken);

                    writer.Add(
                        new NativeEdge
                        {
                            GraphId = 7,
                            FromId = 2,
                            ToId = 3,
                        });

                    await writer.SaveChangesAsync(cancellationToken);
                    await write.CommitAsync(cancellationToken);
                }

                await using var committed = database.CreateContext();
                var rows = await committed
                    .Set<NativeEdge>()
                    .Select(edge => new
                    {
                        edge.FromId,
                        edge.ToId,
                    })
                    .ToArrayAsync(cancellationToken);

                committedEdges = rows
                    .Select(edge => (edge.FromId, edge.ToId))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }
        }
        catch (Exception error)
        {
            interleavingError = error;
        }
        finally
        {
            barrier.Release();
        }

        var answer = await running;
        var commands = database.Probe.Commands;

        // Assert
        Assert.True(paused);
        Assert.Null(interleavingError);
        Assert.False(answer);
        Assert.Equal(1, discoveredB);
        Assert.Equal(2, visitedAtPause);
        Assert.Equal(1, barrier.Inserted);
        Assert.Equal(1, removed);
        Assert.Equal((2L, 3L), Assert.Single(committedEdges));
        Assert.Equal(0, readersAtPause);
        Assert.Same(transaction, transactionAtPause);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Same(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction()
                .Connection);

        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.DoesNotContain(commands, command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task ExecuteAsync_Final_EmptyCandidateAndZeroCapacityEofRejectReplacedHostTransaction(
        string target,
        bool zeroTransitions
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 3,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        NativeContext? current = null;
        IDbContextTransaction? replacement = null;
        var interceptor = new NativeReadBoundaryInterceptor(
            sql => GraphNativeSqlPatterns
                .NativeEdgeSource()
                .IsMatch(sql),
            () =>
            {
                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                var previous = current!.Database.CurrentTransaction!;
                previous.Rollback();
                previous.Dispose();

                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                replacement = current.Database.BeginTransaction(IsolationLevel.RepeatableRead);
            });

        await using var context = database.CreateContext(interceptor: interceptor);
        current = context;
        await using var original = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = zeroTransitions
                        ? 0
                        : null,
                })
            .ReachabilityBetween(1, 3);

        // Act
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));
        await using var replacementCleanup = replacement;

        _output.WriteLine(error?.ToString() ?? "No execution failure.");
        var failures = true switch
        {
            _ when error is AggregateException aggregate => aggregate
                .Flatten()
                .InnerExceptions
                .ToArray(),
            _ when error is null => [],
            _ => new[] { error },
        };

        foreach (var failure in failures)
        {
            _output.WriteLine(
                "Failure type="
                + failure.GetType()
                    .FullName
                + "; reason="
                + (failure is GraphQueryException graph
                    ? graph.Reason.ToString()
                    : "none")
                + "; RequiresHostAbort="
                + (failure
                        .Data["RequiresHostAbort"]
                        ?.ToString()
                    ?? "unset")
                + "; RequiresSessionDiscard="
                + (failure
                        .Data["RequiresSessionDiscard"]
                        ?.ToString()
                    ?? "unset"));
        }

        // Assert
        Assert.True(interceptor.Triggered);

        if (zeroTransitions)
        {
            var combined = Assert.IsType<AggregateException>(error);
            Assert.Collection(
                combined.InnerExceptions,
                primary =>
                {
                    var changed = Assert.IsType<GraphQueryException>(primary);
                    Assert.Equal(GraphQueryFailureReason.SessionChanged, changed.Reason);
                    Assert.Null(changed.InnerException);
                },
                cleanup =>
                {
                    var cleanupFailures = Assert.IsType<AggregateException>(cleanup);
                    Assert.Collection(
                        cleanupFailures.InnerExceptions,
                        classification =>
                        {
                            var recovery = Assert.IsType<GraphQueryException>(classification);
                            Assert.Equal(GraphQueryFailureReason.CleanupRequiresHostAbort, recovery.Reason);
                            Assert.True(Assert.IsType<bool>(recovery.Data["RequiresHostAbort"]));
                            Assert.True(Assert.IsType<bool>(recovery.Data["RequiresSessionDiscard"]));
                            Assert.Null(recovery.InnerException);
                        },
                        attempts =>
                        {
                            var drops = Assert.IsType<AggregateException>(attempts);
                            Assert.Equal(3, drops.InnerExceptions.Count);
                            Assert.All(
                                drops.InnerExceptions,
                                failure =>
                                {
                                    var changed = Assert.IsType<GraphQueryException>(failure);
                                    Assert.Equal(GraphQueryFailureReason.SessionChanged, changed.Reason);
                                    Assert.Null(changed.InnerException);
                                    Assert.Null(changed.Data["RequiresHostAbort"]);
                                    Assert.Null(changed.Data["RequiresSessionDiscard"]);
                                });
                        });
                });
        }
        else
        {
            var changed = Assert.IsType<GraphQueryException>(error);
            Assert.Equal(GraphQueryFailureReason.SessionChanged, changed.Reason);
            Assert.Null(changed.InnerException);
            Assert.Single(failures);
        }

        Assert.NotNull(replacement);
        Assert.NotSame(original, replacement);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task OpenAsync_HeldLogicalSession_RejectsContextOrSharedConnectionOverlapBeforeNativeIo(
        string target,
        bool sharedConnection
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
        await using var first = database.CreateContext();
        await using var other = database.CreateContext();
        await using var transaction = await first.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var firstBinding = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var held = await MySqlGraphSession.OpenAsync(firstBinding, execution, true, cancellationToken);
        var rejectedContext = sharedConnection
            ? other
            : first;

        IDbContextTransaction? sharedTransaction = null;

        if (sharedConnection)
        {
            other.Database.SetDbConnection(first.Database.GetDbConnection(), contextOwnsConnection: false);
            sharedTransaction = await other.Database.UseTransactionAsync(
                transaction.GetDbTransaction(),
                cancellationToken);
        }

        await using var sharedTransactionCleanup = sharedTransaction;
        var rejectedBinding = rejectedContext
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await MySqlGraphReadScope.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken));

        var rejectedCommands = database.Probe.Commands;
        var originalLeaseError = Record.Exception(() => held.Validate(cancellationToken));
        var secondError = await Record.ExceptionAsync(async () =>
            await MySqlGraphReadScope.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken));

        var repeatedCommands = database.Probe.Commands;
        await held.DisposeAsync();
        var fresh = await MySqlGraphSession.OpenAsync(rejectedBinding, secondExecution, true, cancellationToken);
        var freshLeaseError = Record.Exception(() => fresh.Validate(cancellationToken));
        await fresh.DisposeAsync();
        var freshAnswer = await rejectedContext
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ContainsNodeAsync(1, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(secondError)
                .Reason);

        Assert.Empty(rejectedCommands);
        Assert.Empty(repeatedCommands);
        Assert.Null(originalLeaseError);
        Assert.Null(freshLeaseError);
        Assert.True(freshAnswer);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT VERSION()",
                StringComparison.Ordinal));

        Assert.Same(first.Database.GetDbConnection(), rejectedContext.Database.GetDbConnection());
        Assert.Equal(sharedConnection, !ReferenceEquals(first, rejectedContext));
        Assert.Same(transaction, first.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            first.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ReadOnlyStores))]
    public async Task Observe_NativeReadOnlyHostTransaction_AllowsCTEReadsAndNeverUpgradesForWorkspaceExecution(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureReadOnlyInstalled
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var nativeTransaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            isReadOnly: true,
            cancellationToken);

        await using var borrowedTransaction = await context.Database.UseTransactionAsync(
            nativeTransaction,
            cancellationToken);

        var selectOne = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        bool selected;
        IReadOnlyList<NativeCommandObservation> selectCommands;

        // Act
        using (database.Probe.Observe())
        {
            selected = await scope.CanReachAsync(1, 4, cancellationToken);
            selectCommands = database.Probe.Commands;
        }

        var workspace = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 });
        bool? answer = null;
        using var observation = database.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
            answer = await workspace.CanReachAsync(1, 4, cancellationToken));

        var workspaceCommands = database.Probe.Commands;
        var absentTables = new List<Exception?>();
        long installedRows = 0;

        if (installed)
        {
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                var rows = await GraphTemporaryWorksetTests.ScalarAsync(
                    context,
                    $$"""SELECT COUNT(*) FROM `ReadOnlyWork{{role}}`""",
                    cancellationToken);

                installedRows += Convert.ToInt64(rows, CultureInfo.InvariantCulture);
            }
        }
        else
        {
            foreach (var command in workspaceCommands.Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal)))
            {
                var table = GraphNativeSqlPatterns
                    .TemporaryTable()
                    .Match(command.Sql)
                    .Groups["table"].Value;

                absentTables.Add(
                    await Record.ExceptionAsync(async () =>
                        await GraphTemporaryWorksetTests.ScalarAsync(
                            context,
                            $$"""SELECT COUNT(*) FROM {{table}}""",
                            cancellationToken)));
            }
        }

        await using var write = connection.CreateCommand();
        write.Transaction = nativeTransaction;
        write.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (@id)";
        write.Parameters.Add(new MySqlParameter("id", MySqlDbType.Int64) { Value = 1234567L });
        var stillReadOnly = await Record.ExceptionAsync(async () =>
            await write.ExecuteNonQueryAsync(cancellationToken));

        _output.WriteLine(error?.ToString() ?? "Read-only workspace returned without an exception.");

        if (error is AggregateException aggregate)
        {
            var innerFailures = aggregate.Flatten()
                .InnerExceptions;

            // WHY: Capture the flattened failures once and report them in their recorded order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var failureIndex = 0; failureIndex < innerFailures.Count; failureIndex++)
            {
                var failure = innerFailures[failureIndex];
                _output.WriteLine(
                    "Read-only failure="
                    + failure.GetType()
                        .FullName
                    + "; nativeCode="
                    + (failure is MySqlException native
                        ? native.Number.ToString(CultureInfo.InvariantCulture)
                        : "none")
                    + "; reason="
                    + (failure is GraphQueryException graph
                        ? graph.Reason.ToString()
                        : "none")
                    + "; RequiresHostAbort="
                    + (failure
                            .Data["RequiresHostAbort"]
                            ?.ToString()
                        ?? "unset")
                    + "; RequiresSessionDiscard="
                    + (failure
                            .Data["RequiresSessionDiscard"]
                            ?.ToString()
                        ?? "unset"));
            }
        }

        // Assert
        Assert.True(selected);
        Assert.Equal(1, Convert.ToInt32(selectOne, CultureInfo.InvariantCulture));
        Assert.Contains(selectCommands, command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        Assert.Null(answer);

        // WHY: The failed workspace admission leaves ownership uncertain; cleanup remains an
        // independent failure while the original native rejection is preserved as the primary.
        var combined = Assert.IsType<AggregateException>(error);
        Assert.Equal(
            1792,
            Assert.IsType<MySqlException>(combined.InnerExceptions[0])
                .Number);

        Assert.Contains(
            combined.Flatten()
                .InnerExceptions,
            failure => failure is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });

        Assert.Equal(
            1792,
            Assert.IsType<MySqlException>(stillReadOnly)
                .Number);

        if (installed)
        {
            Assert.Equal(0, installedRows);
            Assert.Single(
                workspaceCommands,
                command => command.Sql.StartsWith(
                    "INSERT INTO `ReadOnlyWorkOwner` ",
                    StringComparison.Ordinal));

            Assert.DoesNotContain(
                workspaceCommands,
                command => command.Sql.StartsWith(
                        "INSERT ",
                        StringComparison.Ordinal)
                    && !command.Sql.StartsWith("INSERT INTO `ReadOnlyWorkOwner` ", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(absentTables))
                    .Number);

            Assert.DoesNotContain(
                workspaceCommands,
                command => command.Sql.StartsWith(
                    "INSERT ",
                    StringComparison.Ordinal));
        }

        Assert.DoesNotContain(
            workspaceCommands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(DROP|UPDATE|DELETE|COMMIT|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(borrowedTransaction, context.Database.CurrentTransaction);
        Assert.Same(connection, nativeTransaction.Connection);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ChangeDatabaseAsync_ChangingDatabaseOnTheSamePhysicalSession_InvalidatesTheHeldGraphReadView(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var secondDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(firstDatabase, cancellationToken);
        await GraphDirectReadTests.SeedLiteralAsync(secondDatabase, cancellationToken);
        int otherEdges;

        await using (var other = secondDatabase.CreateContext())
        {
            await other
                .Set<NativeEdge>()
                .ExecuteDeleteAsync(cancellationToken);

            otherEdges = await other
                .Set<NativeEdge>()
                .CountAsync(cancellationToken);
        }

        await using var context = firstDatabase.CreateContext();
        var originalEdges = await context
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var source = new MySqlGraphReadSource<long, long, SimpleEdgeKey<long>>(request);
        var originalNode = await source.InspectNodeAsync(1, execution, cancellationToken);
        var held = source.GetInitializedSession(execution, cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        var originalThread = connection.ServerThread;
        using var observation = firstDatabase.Probe.Observe();

        // Act
        await connection.ChangeDatabaseAsync(secondDatabase.Name, cancellationToken);
        var changedDatabase = connection.Database;
        var changedThread = connection.ServerThread;
        var error = Record.Exception(() => held.Validate(cancellationToken));
        var commandsBeforeCleanup = firstDatabase.Probe.Commands;
        var cleanupError = await Record.ExceptionAsync(async () => await source.DisposeAsync());
        var preservedTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        var stateAfterCleanup = connection.State;
        _output.WriteLine(
            "Changed native database="
            + changedDatabase
            + "; thread unchanged="
            + (originalThread == changedThread)
            + "; host transaction preserved="
            + preservedTransaction);

        _output.WriteLine(error?.ToString() ?? "The changed database was not rejected.");

        // Assert
        Assert.True(originalNode.Exists);
        Assert.True(originalEdges > 0);
        Assert.Equal(0, otherEdges);
        Assert.Equal(secondDatabase.Name, changedDatabase);
        Assert.Equal(originalThread, changedThread);
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(commandsBeforeCleanup);
        Assert.Null(cleanupError);
        Assert.True(preservedTransaction);
        Assert.Equal(ConnectionState.Open, stateAfterCleanup);
        Assert.Equal(0, firstDatabase.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_ACompatibleNativeTransactionWrapper_ChangeStillInvalidatesTheStrictReadAdapter(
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
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var original = await context.Database.UseTransactionAsync(native, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var read = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Ending original precedes the next host-wrapper/context/visibility action (await using var replacement
        // = await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition
        // is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await original!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var error = Record.Exception(read.Validate);

        // WHY: This explicit read.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var cleanupError = await Record.ExceptionAsync(async () => await read.DisposeAsync());
        var fresh = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        fresh.Validate();
        await fresh.DisposeAsync();
        var answer = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.NotSame(original, replacement);
        Assert.Same(original, read.Transaction);
        Assert.Same(native, replacement!.GetDbTransaction());
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Null(cleanupError);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(1, Convert.ToInt32(answer, CultureInfo.InvariantCulture));
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void ConfigureReadOnlyInstalled(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("ReadOnlyWork"));
    }

    private sealed class PauseAfterDiscoveredNode : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _discovered;
        private bool _paused;

        internal Task Reached => _reached.Task;
        internal string VisitedTable { get; private set; } = string.Empty;
        internal int Inserted { get; private set; }

        internal void Release() => _released.TrySetResult();

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            var match = Regex.Match(
                command.CommandText,
                @"^INSERT INTO (?<table>`(?:doka_g_[0-9A-Fa-f]+_v|ReadOnlyWorkVisited)`) .*\) SELECT ");

            if (!_discovered
                && result == 1
                && match.Success)
            {
                _discovered = true;
                VisitedTable = match.Groups["table"].Value;
                Inserted = result;
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_discovered
                && !_paused
                && command.CommandText != "SHOW COUNT(*) WARNINGS")
            {
                // WHY: Pause after discovery's warning reader closes, preserving its native completion proof.
                _paused = true;
                _reached.TrySetResult();
                await _released.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}

/// <summary>Changes a host boundary only after the selected real native reader has finished.</summary>
internal sealed class NativeReadBoundaryInterceptor : DbCommandInterceptor
{
    private readonly Action _afterRead;
    private readonly int _minimumFields;
    private readonly bool _requireRows;
    private readonly Func<string, bool> _selected;
    private int _readRows;
    private int _triggered;

    internal NativeReadBoundaryInterceptor(
        Func<string, bool> selected,
        Action afterRead,
        bool requireRows = false,
        int minimumFields = 0
    )
    {
        _selected = selected;
        _afterRead = afterRead;
        _requireRows = requireRows;
        _minimumFields = minimumFields;
    }

    internal bool Triggered => Volatile.Read(ref _triggered) != 0;
    internal int ReadRows => Volatile.Read(ref _readRows);
    internal int MatchedFieldCount { get; private set; }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        if (_selected(command.CommandText)
            && !Triggered
            && result.FieldCount >= _minimumFields)
        {
            MatchedFieldCount = result.FieldCount;

            return ValueTask.FromResult<DbDataReader>(
                new BoundaryReader(
                    result,
                    AfterRead,
                    () => Interlocked.Increment(ref _readRows)));
        }

        return ValueTask.FromResult(result);
    }

    private void AfterRead()
    {
        if ((!_requireRows || ReadRows != 0)
            && Interlocked.Exchange(ref _triggered, 1) == 0)
        {
            _afterRead();
        }
    }

    private sealed class BoundaryReader : ForwardingDbDataReader
    {
        private readonly Action _afterRead;
        private readonly DbDataReader _reader;
        private readonly Action _rowRead;

        internal BoundaryReader(
            DbDataReader reader,
            Action afterRead,
            Action rowRead
        )
            : base(reader)
        {
            _reader = reader;
            _afterRead = afterRead;
            _rowRead = rowRead;
        }

        public override object this[
            int ordinal
        ] => _reader[ordinal];

        public override object this[
            string name
        ] => _reader[name];

        public override int Depth => _reader.Depth;
        public override int FieldCount => _reader.FieldCount;
        public override bool HasRows => _reader.HasRows;
        public override bool IsClosed => _reader.IsClosed;
        public override int RecordsAffected => _reader.RecordsAffected;

        public override bool GetBoolean(
            int ordinal
        ) => _reader.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => _reader.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int index,
            int length
        ) => _reader.GetBytes(ordinal, offset, buffer, index, length);

        public override char GetChar(
            int ordinal
        ) => _reader.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int index,
            int length
        ) => _reader.GetChars(ordinal, offset, buffer, index, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _reader.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _reader.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _reader.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _reader.GetDouble(ordinal);

        public override IEnumerator GetEnumerator() => _reader.GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => _reader.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _reader.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _reader.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _reader.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _reader.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _reader.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _reader.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _reader.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => _reader.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => _reader.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => _reader.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => _reader.IsDBNull(ordinal);

        public override bool NextResult() => _reader.NextResult();

        public override bool Read()
        {
            var read = _reader.Read();

            if (read)
            {
                _rowRead();
            }

            return read;
        }

        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var read = await _reader.ReadAsync(cancellationToken);

            if (read)
            {
                _rowRead();
            }

            return read;
        }

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => _reader.NextResultAsync(cancellationToken);

        protected override void CloseReader()
        {
            _reader.Close();
            _afterRead();
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                _reader.Dispose();
                _afterRead();
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            await _reader.DisposeAsync();
            _afterRead();
        }

        // WHY: This fixture originally inherited DbDataReader.CloseAsync's synchronous
        // virtual Close dispatch; retaining that path preserves its callback/counter oracle.
        protected override Task CloseReaderAsync() => CloseReaderSynchronouslyAsync();
    }
}
