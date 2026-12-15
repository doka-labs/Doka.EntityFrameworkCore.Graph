namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
