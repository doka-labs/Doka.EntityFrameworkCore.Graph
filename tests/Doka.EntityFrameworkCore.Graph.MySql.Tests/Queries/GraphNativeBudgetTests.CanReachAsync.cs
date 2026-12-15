namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        List<Exception?> missingTemporary = [];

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
                    await Record.ExceptionAsync(async () => await GraphTemporaryWorksetTests.ScalarAsync(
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
                command => command.Sql.StartsWith("DELETE FROM `BudgetWorkOwner`", StringComparison.Ordinal));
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
            command => Regex.IsMatch(command.Sql, @"\b(COMMIT|TRUNCATE|ALTER)\b", RegexOptions.IgnoreCase));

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
        var error = await Record.ExceptionAsync(async ()
            => answer = await query.CanReachAsync(1, 2, cancellationToken));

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
}
