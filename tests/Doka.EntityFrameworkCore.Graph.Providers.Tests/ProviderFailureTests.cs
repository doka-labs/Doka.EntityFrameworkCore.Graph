namespace Doka.Graph.Providers.Tests;

/// <summary>Checks exact/exploratory boundaries, original cancellation and native reader cleanup.</summary>
public sealed class ProviderFailureTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderFailureTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Separates exact failure from exploratory uncertainty without leaving an active native reader.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_ExhaustedTransitionBudget_NeverReturnsAnUnprovedCompleteResult(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var query = ProviderSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 })
            .ReachableFrom(1);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToListAsync(cancellationToken));
        var exploration = await query.ExploreAsync(cancellationToken);
        var count = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.False(exploration.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
        Assert.Empty(exploration);
        Assert.Equal(6L, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Host ceilings cap larger per-call budgets rather than allowing fluent options to escape policy.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_HostLimits_CannotBeRaisedByIndividualRequests(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            await ProviderSeed.InitializeAsync(database, seed, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        }

        await using var host = database.CreateContext(options => options.QueryLimits(
            new GraphQueryOptions { MaxExaminedTransitions = 0 }));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var query = ProviderSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 })
            .PathsBetween(1, 4);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ShortestAsync(cancellationToken));
        var explored = await query.ExploreShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.False(explored.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, explored.StopReason);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains original cancellation identity and leaves closed borrowed connections closed.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_PrecanceledTerminals_PreserveCancellationBeforeNativeExecution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var query = ProviderSeed.Scope(host)
            .Nodes;

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        // Act
        var exact = await Record.ExceptionAsync(() => query.ToListAsync(canceled.Token));
        var explored = await Record.ExceptionAsync(() => query.ExploreAsync(canceled.Token));
        var page = await Record.ExceptionAsync(() => query.ExplorePageAsync(
            new GraphPageRequest.Offset(0, 0, true),
            canceled.Token));

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(exact, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(explored, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(page, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            ConnectionState.Closed,
            host.Database.GetDbConnection()
                .State);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// Early stream disposal releases native ownership before the next command reuses its Host context.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AsAsyncEnumerable_EarlyStreamDisposal_ReleasesNativeOwnershipForTheNextRequest(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var returned = 0;

        // Act
        await foreach (var node in ProviderSeed
            .Scope(host)
            .Nodes
            .AsAsyncEnumerable(cancellationToken)

            // WHY: AsAsyncEnumerable already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            returned += node.Key > 0
                ? 1
                : 0;

            break;
        }

        var count = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        var edges = await ProviderSeed
            .Scope(host)
            .Edges
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, returned);
        Assert.Equal(6L, count);
        Assert.Equal(1L, edges);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rejects an unqualified Host SQL root while retaining ordinary same-context EF composition.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_UnknownHostSql_IsRejectedInsteadOfInheritingGraphResultProvenance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var graph = ProviderSeed.Scope(host);
        var unknown = host
            .Nodes
            .FromSqlRaw("SELECT * FROM \"ProviderNodes\"")
            .AsNoTracking();

        var joined = graph.Nodes.Join(
            unknown,
            node => node.Key,
            row => row.Id,
            (node, row) => new
            {
                node.Key,
                row.Name,
            });

        // Act
        var failure = await Record.ExceptionAsync(() => joined.ToListAsync(cancellationToken));
        var recovered = await graph
            .Nodes
            .WhereExists(
                host.Nodes.AsNoTracking(),
                (node, row) => node.Key == row.Id)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(6L, recovered);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A zero retained-state budget cannot advertise an unproved complete native page.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToPageAsync_RetainedStateExhaustion_KeepsPageCompletenessAndTotalCountSeparate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var query = ProviderSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 })
            .Nodes
            .OrderBy(node => node.Key);

        var request = new GraphPageRequest.Offset(0, 2, true);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToPageAsync(request, cancellationToken));
        var explored = await query.ExplorePageAsync(request, cancellationToken);
        var recovered = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(GraphStopReason.RetainedStateLimit, explored.StopReason);
        Assert.False(explored.IsComplete);
        Assert.True(explored.TotalCountRequested);
        Assert.Null(explored.ProvenPage);
        Assert.True(explored.ProvenTotalCount is null or 6L);
        Assert.Empty(explored.Candidates);
        Assert.Equal(6L, recovered);
    }

    /// <summary>Checks the deterministic zero-duration contract without a runtime-speed threshold.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_ZeroElapsedBudget_StopsAtExecutionStartAndReleasesNativeOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        // WHY: The execution contract rejects elapsed >= limit, so zero is deterministic even when
        // two native clock readings coincide; this tests policy and introduces no performance gate.
        var query = ProviderSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero })
            .PathsBetween(1, 4);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ShortestAsync(cancellationToken));
        var explored = await query.ExploreShortestAsync(cancellationToken);
        var recovered = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(GraphStopReason.ElapsedTimeLimit, explored.StopReason);
        Assert.False(explored.IsComplete);
        Assert.Equal(
            11L,
            Assert.Single(recovered.Path!)
                .Edge.Key);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
