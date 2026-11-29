namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphNativeBudgetTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeBudgetTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string, bool> BudgetDimensions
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

    public static TheoryData<string, bool> ProofCases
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

    public static TheoryData<string, bool, string> PathProofCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var shortest in new[] { false, true })
                {
                    cases.Add(target.Alias, shortest, "found");
                    cases.Add(target.Alias, shortest, "no-route");
                    cases.Add(target.Alias, shortest, "unknown");
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ExploratoryTerminals
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "reachability");
                cases.Add(target.Alias, "find");
                cases.Add(target.Alias, "shortest");
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(BudgetDimensions))]
    public async Task ExecuteAsync_ExactNativeQueries_ThrowTheEffectiveHostCapEvenWhenCallRequestsMore(
        string target,
        bool retainedStates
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
        var limit = retainedStates
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        await using var context = database.CreateContext(graphOptions: options => options.QueryLimits(limit));
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 1000,
                })
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(
            retainedStates
                ? GraphBudgetKind.RetainedSearchStates
                : GraphBudgetKind.ExaminedTransitions,
            budget.Budget);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(BudgetDimensions))]
    public async Task ExploreAsync_ExploratoryNativeQueries_ReportUnknownForUnprovedZeroBudgetSearches(
        string target,
        bool retainedStates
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

        var options = retainedStates
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(options)
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ExploreAsync(cancellationToken);

        // Assert
        Assert.Null(result.IsReachable);
        Assert.False(result.IsComplete);
        Assert.Equal(
            retainedStates
                ? GraphStopReason.RetainedStateLimit
                : GraphStopReason.TransitionLimit,
            result.StopReason);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_CallBudget_OverridesADefaultWithoutChangingTheSharedModelsOtherContextLimits(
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
        await using var limited = database.CreateContext(
            graphOptions: options => options.QueryLimits(
                new GraphQueryOptions { MaxExaminedTransitions = 0 }));

        await using var defaults = database.CreateContext(
            graphOptions: options => options.QueryDefaults(
                new GraphQueryOptions { MaxExaminedTransitions = 0 }));

        await using var firstTransaction = await limited.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var secondTransaction = await defaults.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var limitedQuery = limited
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 4);

        var explicitQuery = defaults
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            .ReachabilityBetween(1, 4);

        // Act
        var error = await Record.ExceptionAsync(() => limitedQuery.ExecuteAsync(cancellationToken));
        var reachable = await explicitQuery.ExecuteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.True(reachable);
        Assert.Same(limited.Model, defaults.Model);
        Assert.Same(firstTransaction, limited.Database.CurrentTransaction);
        Assert.Same(secondTransaction, defaults.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectNodeAsync_NativeIo_ConsumesTheExistingElapsedScopeAndCleansTheBorrowedHostView(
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
        var clock = new ManualExecutionClock();
        var interceptor = new AdvanceAfterNativeRead(clock);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 1000,
            },
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        var source = new MySqlGraphReadSource<long, long, SimpleEdgeKey<long>>(request);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await source.InspectNodeAsync(1, execution, cancellationToken));

        await source.DisposeAsync();

        // Assert
        Assert.True(interceptor.Advanced);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "SELECT VERSION()",
                    StringComparison.Ordinal)
                && command.HasTransaction);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ConsumerPauseCountsInTheSameElapsedScopeWhileAClosedReaderBatch_IsRetained(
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

        var request = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CreateRequest(GraphStructuralOperation.Reachability, 1, 4, false);

        var clock = new ManualExecutionClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 1000,
            },
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        var source = new MySqlGraphReadSource<long, long, SimpleEdgeKey<long>>(request);
        var node = await source.InspectNodeAsync(1, execution, cancellationToken);
        var destination = await source.InspectNodeAsync(4, execution, cancellationToken);
        var cursor = await source.OpenEdgesAsync(
            node.CanonicalKey,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var batch = await cursor.ReadAsync(cancellationToken);
        var firstCount = batch?.Count ?? 0;
        var retainedAtPause = execution.RetainedRecords;
        var readersAtPause = database.Probe.OpenReaders;
        var commandsBeforePause = database.Probe.Commands.Count;
        clock.Advance(TimeSpan.FromTicks(11));
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        var commandsAfterResume = database.Probe.Commands.Count;
        batch?.Dispose();
        await cursor.DisposeAsync();
        await source.DisposeAsync();

        // Assert
        Assert.True(node.Exists);
        Assert.True(destination.Exists);
        Assert.Equal(2, firstCount);
        Assert.True(retainedAtPause > 0);
        Assert.Equal(0, readersAtPause);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(commandsBeforePause, commandsAfterResume);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_SufficientNativeExplorationCaps_ReturnCompletedPositiveAndNegativeProofs(
        string target,
        bool expected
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

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                })
            .ReachabilityBetween(
                1,
                expected
                    ? 4
                    : 6);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ExploreAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, result.IsReachable);
        Assert.True(result.IsComplete);
        Assert.Equal(GraphStopReason.Completed, result.StopReason);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`NativeEdges`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task CanReachAsync_RejectedAndDuplicateCandidates_StillConsumeTheirNativeTransitionExaminations(
        string target,
        bool duplicate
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
                Enumerable
                    .Range(1, 4)
                    .Select(id => new NativeNode
                    {
                        GraphId = 7,
                        Id = id,
                    }));

            seed.AddRange(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                },
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 3,
                },
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 2,
                    ToId = 1,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var scope = duplicate
            ? original
            : original.WhereTraversalEdges(edge => false);

        var limit = duplicate
            ? 2L
            : 1L;

        var limited = scope.WithQueryOptions(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = limit,
                MaxRetainedSearchStates = 1000,
            });

        var sufficient = scope.WithQueryOptions(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = limit + 1,
                MaxRetainedSearchStates = 1000,
            });

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => limited.CanReachAsync(1, 4, cancellationToken));
        var completed = await sufficient
            .ReachabilityBetween(1, 4)
            .ExploreAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.False(completed.IsReachable);
        Assert.True(completed.IsComplete);
        Assert.Equal(GraphStopReason.Completed, completed.StopReason);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(PathProofCases))]
    public async Task ExploreShortestAsync_PublicPathExploration_DistinguishesFoundNoRouteAndUnknownForBothTerminals(
        string target,
        bool shortest,
        string outcome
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

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = outcome == "unknown"
                        ? 1
                        : 1000,
                    MaxRetainedSearchStates = 10000,
                })
            .PathsBetween(
                1,
                outcome == "no-route"
                    ? 6
                    : 4);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ExploreShortestAsync(cancellationToken)
            : await query.ExploreFindAsync(cancellationToken);

        // Assert
        if (outcome == "unknown")
        {
            Assert.False(result.IsComplete);
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
        else
        {
            Assert.True(result.IsComplete);
            Assert.Equal(GraphStopReason.Completed, result.StopReason);
            var proof = Assert.IsType<GraphPathResult<long, long, SimpleEdgeKey<long>>>(result.Result);
            Assert.Equal(
                outcome == "found"
                    ? GraphPathOutcome.Found
                    : GraphPathOutcome.NoRoute,
                proof.Outcome);

            if (outcome == "found")
            {
                var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(proof.Path);
                GraphDirectReadTests.AssertLiteralWitness(path, 1, 4);

                if (shortest)
                {
                    Assert.Equal(2, path.Count);
                }
            }
            else
            {
                Assert.Null(proof.Path);
            }
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task CanReachAsync_EarlyPositivePublicReachability_CleansTemporaryOrInstalledRowsWithoutHostCommit(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalledScalar
                : NativeGraphDefinitions.ConfigureScalar,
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
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                });

        using var observation = database.Probe.Observe();

        // Act
        var answer = await query.CanReachAsync(1, 2, cancellationToken);
        var commands = database.Probe.Commands;
        var installedRows = 0L;
        var missingTemporary = new List<Exception?>();

        if (installed)
        {
            // WHY: Read each installed workset count before adding it to the shared cleanup total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                installedRows += Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM `BudgetWork{{role}}`""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);
            }
        }
        else
        {
            foreach (var command in commands.Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal)))
            {
                var table = GraphNativeSqlPatterns
                    .TemporaryTable()
                    .Match(command.Sql)
                    .Groups["table"].Value;

                missingTemporary.Add(
                    await Record.ExceptionAsync(async () =>
                        await GraphTemporaryWorksetTests.ScalarAsync(
                            context,
                            $$"""SELECT COUNT(*) FROM {{table}}""",
                            cancellationToken)));
            }
        }

        await using var observer = database.CreateContext();
        var committed = await observer
            .Set<NativeNode>()
            .AnyAsync(row => row.Id == 999, cancellationToken);

        var hostPreserved = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(answer);
        Assert.True(hostPreserved);
        Assert.False(committed);
        Assert.Equal(0, installedRows);

        if (installed)
        {
            Assert.Contains(
                commands,
                command => command.Sql.StartsWith(
                    "DELETE FROM `BudgetWorkOwner`",
                    StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(3, missingTemporary.Count);
            Assert.All(
                missingTemporary,
                error => Assert.Equal(
                    1146,
                    Assert.IsType<MySqlException>(error)
                        .Number));
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(COMMIT|TRUNCATE|ALTER)\b",
                RegexOptions.IgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_EarlyPositiveProof_DoesNotEscapeAFailedRequiredCleanupAsSuccess(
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
        var interceptor = new FailFirstOwnedDrop();
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                });

        bool? answer = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            answer = await query.CanReachAsync(1, 2, cancellationToken));

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Null(answer);
        var failures = Assert.IsType<AggregateException>(error);
        Assert.Collection(
            failures.InnerExceptions,
            state =>
            {
                var recovery = Assert.IsType<GraphQueryException>(state);
                Assert.Equal(GraphQueryFailureReason.CleanupRequiresHostAbort, recovery.Reason);
                Assert.True(Assert.IsType<bool>(recovery.Data["RequiresHostAbort"]));
                Assert.True(Assert.IsType<bool>(recovery.Data["RequiresSessionDiscard"]));
            },
            cleanup =>
            {
                var original = Assert.Single(
                    Assert.IsType<AggregateException>(cleanup)
                        .InnerExceptions);

                Assert.Same(interceptor.Failure, original);
            });

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExploratoryTerminals))]
    public async Task ExploreAsync_PublicExplorationCancellationAfterAClosedAdmissionReader_NeverReturnsPartialSuccess(
        string target,
        string terminal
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

        await SeedLinearPrefixAsync(database, cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var readersWhenCanceled = -1;
        var interceptor = new NativeReadBoundaryInterceptor(
            sql => GraphNativeSqlPatterns
                .NativeEdgeSource()
                .IsMatch(sql),
            () =>
            {
                // WHY: The context and its awaited readers finish before this callback's cancellation source and
                // database dispose.
                // ReSharper disable once AccessToDisposedClosure
                readersWhenCanceled = database.Probe.OpenReaders;

                // WHY: The context and its awaited readers finish before this callback's cancellation source and
                // database dispose.
                // ReSharper disable once AccessToDisposedClosure
                canceled.Cancel();
            },
            requireRows: true,
            minimumFields: 4);

        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                });

        object? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            result = terminal switch
            {
                "reachability" => await scope
                    .ReachabilityBetween(1, 3)
                    .ExploreAsync(canceled.Token),
                "find" => await scope
                    .PathsBetween(1, 3)
                    .ExploreFindAsync(canceled.Token),
                "shortest" => await scope
                    .PathsBetween(1, 3)
                    .ExploreShortestAsync(canceled.Token),
                _ => throw new ArgumentOutOfRangeException(nameof(terminal)),
            };
        });

        var commands = database.Probe.Commands;
        var missingTables = new List<Exception?>();

        foreach (var command in commands.Where(command => command.Sql.StartsWith(
            "CREATE TEMPORARY TABLE ",
            StringComparison.Ordinal)))
        {
            var table = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(command.Sql)
                .Groups["table"].Value;

            missingTables.Add(
                await Record.ExceptionAsync(async () =>
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM {{table}}""",
                        cancellationToken)));
        }

        _output.WriteLine(error?.ToString() ?? "Exploration returned without cancellation.");

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(1, interceptor.ReadRows);
        Assert.True(interceptor.MatchedFieldCount >= 4);
        Assert.Equal(0, readersWhenCanceled);
        Assert.Null(result);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            terminal == "reachability"
                ? 3
                : 0,
            missingTables.Count);

        Assert.All(
            missingTables,
            missing => Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(missing)
                    .Number));

        Assert.Equal(
            missingTables.Count,
            commands.Count(command => command.Sql.StartsWith(
                "DROP TEMPORARY TABLE ",
                StringComparison.Ordinal)));

        foreach (var created in commands.Where(command => command.Sql.StartsWith(
            "CREATE TEMPORARY TABLE ",
            StringComparison.Ordinal)))
        {
            var table = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(created.Sql)
                .Groups["table"].Value;

            Assert.Single(commands, command => command.Sql == $$"""DROP TEMPORARY TABLE {{table}}""");
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Same(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction()
                .Connection);

        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_PublicExplorationCancellationAfterSuccessfulHelperClaim_CleansOnlyOwnedState(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalledScalar
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLinearPrefixAsync(database, cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new CancelAfterSuccessfulHelper(installed, canceled);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                })
            .ReachabilityBetween(1, 3);

        GraphReachabilityExploration? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => result = await query.ExploreAsync(canceled.Token));
        var commands = database.Probe.Commands;
        var installedRows = 0L;
        var missingTables = new List<Exception?>();

        if (installed)
        {
            // WHY: Read each installed workset count before adding it to the shared cleanup total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                installedRows += Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM `BudgetWork{{role}}`""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);
            }
        }
        else
        {
            foreach (var command in commands.Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal)))
            {
                var table = GraphNativeSqlPatterns
                    .TemporaryTable()
                    .Match(command.Sql)
                    .Groups["table"].Value;

                missingTables.Add(
                    await Record.ExceptionAsync(async () =>
                        await GraphTemporaryWorksetTests.ScalarAsync(
                            context,
                            $$"""SELECT COUNT(*) FROM {{table}}""",
                            cancellationToken)));
            }
        }

        _output.WriteLine(error?.ToString() ?? "Exploration returned after the helper cancellation.");

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Null(result);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, installedRows);

        if (installed)
        {
            Assert.Equal(1, interceptor.AffectedRows);
            Assert.Single(
                commands,
                command => command.Sql.StartsWith(
                    "INSERT INTO `BudgetWorkOwner` ",
                    StringComparison.Ordinal));

            foreach (var role in new[] { "Current", "Next", "Visited", "Owner" })
            {
                Assert.Single(
                    commands,
                    command => command.Sql.StartsWith(
                        $$"""DELETE FROM `BudgetWork{{role}}` WHERE """,
                        StringComparison.Ordinal));
            }

            Assert.Empty(missingTables);
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(missingTables))
                    .Number);

            var created = Assert.Single(
                commands,
                command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE ",
                    StringComparison.Ordinal));

            var table = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(created.Sql)
                .Groups["table"].Value;

            Assert.Single(commands, command => command.Sql == $$"""DROP TEMPORARY TABLE {{table}}""");
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Same(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction()
                .Connection);

        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_PublicReadOnlyExploration_PreservesNativePrimaryAndUncertainCleanup(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalledScalar
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLinearPrefixAsync(database, cancellationToken);
        var interceptor = new CaptureReadOnlyRejection();
        await using var context = database.CreateContext(interceptor: interceptor);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var nativeTransaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            isReadOnly: true,
            cancellationToken);

        await using var borrowedTransaction = await context.Database.UseTransactionAsync(
            nativeTransaction,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            .ReachabilityBetween(1, 3);

        GraphReachabilityExploration? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => result = await query.ExploreAsync(cancellationToken));
        var commands = database.Probe.Commands;
        var missingTables = new List<Exception?>();
        var installedRows = 0L;

        if (installed)
        {
            // WHY: Read each installed workset count before adding it to the shared cleanup total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                installedRows += Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM `BudgetWork{{role}}`""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);
            }
        }
        else
        {
            foreach (var command in commands.Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal)))
            {
                var table = GraphNativeSqlPatterns
                    .TemporaryTable()
                    .Match(command.Sql)
                    .Groups["table"].Value;

                missingTables.Add(
                    await Record.ExceptionAsync(async () =>
                        await GraphTemporaryWorksetTests.ScalarAsync(
                            context,
                            $$"""SELECT COUNT(*) FROM {{table}}""",
                            cancellationToken)));
            }
        }

        await using var sentinel = connection.CreateCommand();
        sentinel.Transaction = nativeTransaction;
        sentinel.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (@id)";
        sentinel.Parameters.Add(new MySqlParameter("id", MySqlDbType.Int64) { Value = 1234567L });
        var stillReadOnly = await Record.ExceptionAsync(async () =>
            await sentinel.ExecuteNonQueryAsync(cancellationToken));

        _output.WriteLine(error?.ToString() ?? "Read-only exploration returned without a native failure.");

        // Assert
        Assert.Null(result);

        // WHY: Failed admission never established workspace ownership. Preserve the unchanged native
        // primary and the independent cleanup requirement instead of certifying an unowned resource.
        var combined = Assert.IsType<AggregateException>(error);
        var native = Assert.IsType<MySqlException>(combined.InnerExceptions[0]);
        Assert.Same(interceptor.Failure, native);
        Assert.Equal(1792, native.Number);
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

        Assert.Equal(0, installedRows);

        if (installed)
        {
            Assert.Single(
                commands,
                command => command.Sql.StartsWith(
                    "INSERT INTO `BudgetWorkOwner` ",
                    StringComparison.Ordinal));

            Assert.Empty(missingTables);
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(missingTables))
                    .Number);
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(DROP|UPDATE|DELETE|COMMIT|ROLLBACK|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(borrowedTransaction, context.Database.CurrentTransaction);
        Assert.Same(connection, nativeTransaction.Connection);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task SeedLinearPrefixAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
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

    private static void ConfigureInstalledScalar(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("BudgetWork"));
    }

    private sealed class ManualExecutionClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _timestamp);

        internal void Advance(
            TimeSpan elapsed
        ) => Interlocked.Add(ref _timestamp, elapsed.Ticks);
    }

    private sealed class AdvanceAfterNativeRead : DbCommandInterceptor
    {
        private readonly ManualExecutionClock _clock;

        internal AdvanceAfterNativeRead(
            ManualExecutionClock clock
        )
        {
            _clock = clock;
        }

        internal bool Advanced { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Advanced
                && command.CommandText.StartsWith("SELECT VERSION()", StringComparison.Ordinal))
            {
                Advanced = true;
                _clock.Advance(TimeSpan.FromTicks(11));
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailFirstOwnedDrop : DbCommandInterceptor
    {
        internal bool Triggered { get; private set; }
        internal InvalidOperationException Failure { get; } = new("Observed required temporary cleanup failure.");

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal))
            {
                Triggered = true;
                throw Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class CancelAfterSuccessfulHelper : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _canceled;
        private readonly bool _installed;

        internal CancelAfterSuccessfulHelper(
            bool installed,
            CancellationTokenSource canceled
        )
        {
            _installed = installed;
            _canceled = canceled;
        }

        internal bool Triggered { get; private set; }
        internal int AffectedRows { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            var selected = _installed
                ? command.CommandText.StartsWith("INSERT INTO `BudgetWorkOwner` ", StringComparison.Ordinal)
                : command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);

            if (!Triggered && selected)
            {
                Triggered = true;
                AffectedRows = result;
                _canceled.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class CaptureReadOnlyRejection : DbCommandInterceptor
    {
        internal MySqlException? Failure { get; private set; }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.Exception is MySqlException { Number: 1792 } failure)
            {
                Failure ??= failure;
            }

            return Task.CompletedTask;
        }
    }
}
