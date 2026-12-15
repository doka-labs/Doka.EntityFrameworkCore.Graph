namespace Doka.Graph.Consumer.Tests;

/// <summary>Executes exact weighted contracts through an assembly with no friend access.</summary>
public sealed class RoutingCostConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingCostConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Distinguishes integer precision, decimal precision, overflow losers and cost-then-hop ties.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task MinimumAsync_ExactWinners_PreserveLongDecimalAndHopOrder(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, 9007199254740993, 0.1m),
            RoutingConsumerSeed.Link(12, 2, 4, 0, 0.2m),
            RoutingConsumerSeed.Link(13, 1, 4, 9007199254740992, 0.30000000000000000001m),
            RoutingConsumerSeed.Link(14, 1, 3, long.MaxValue, 9m),
            RoutingConsumerSeed.Link(15, 3, 4, long.MaxValue, 9m),
            RoutingConsumerSeed.Link(16, 1, 5, 10, 10m),
            RoutingConsumerSeed.Link(17, 5, 6, 0, 0m),
            RoutingConsumerSeed.Link(18, 1, 6, 10, 10m));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var integer = await scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var fraction = await new RoutingService(host).CheapestAsync(1, 4, RoutingConsumerSeed.Epoch, cancellationToken);
        var tie = await scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 6)
            .MinimumAsync(cancellationToken);

        var self = await scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 1)
            .MinimumAsync(cancellationToken);

        var absent = await scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(4, 1)
            .MinimumAsync(cancellationToken);

        var explored = await scope
            .WithCosts(RoutingGraph.Fare)
            .PathsBetween(1, 4)
            .ExploreMinimumAsync(cancellationToken);

        // Assert
        Assert.True(integer.TryGetPath(out var integerPath));
        Assert.Equal(9007199254740992L, integerPath.Cost);
        Assert.Equal(13L, integerPath.Path[0].Edge.Key);
        Assert.Equal(0.3m, fraction.Path!.Cost);
        Assert.Equal(new long[] { 11, 12 }, fraction.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(10L, tie.Path!.Cost);
        Assert.Equal(
            18L,
            Assert.Single(tie.Path.Path)
                .Edge.Key);

        Assert.Equal(0, self.Path!.Count);
        Assert.Equal(0L, self.Path.Cost);
        Assert.False(absent.TryGetPath(out var noPath));
        Assert.Null(noPath);
        Assert.True(explored.IsComplete);
        Assert.Equal(0.3m, explored.ProvenResult!.Path!.Cost);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Proves signed target relevance and reports range failure only for a winning result.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task MinimumAsync_SignedRelevantCyclesAndWinningOverflow_HaveDistinctOutcomes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, balance: 5, adjustment: 0.1m),
            RoutingConsumerSeed.Link(12, 1, 3, balance: 0, adjustment: 0m),
            RoutingConsumerSeed.Link(13, 3, 3, balance: -1, adjustment: -0.1m),
            RoutingConsumerSeed.Link(14, 2, 4, balance: long.MaxValue, adjustment: 0.2m));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var finite = await scope
            .WithCosts(RoutingGraph.Balance)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var cycle = await scope
            .WithCosts(RoutingGraph.Balance)
            .PathsBetween(1, 3)
            .MinimumAsync(cancellationToken);

        var decimalFinite = await scope
            .WithCosts(RoutingGraph.Adjustment)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var decimalCycle = await scope
            .WithCosts(RoutingGraph.Adjustment)
            .PathsBetween(1, 3)
            .MinimumAsync(cancellationToken);

        var absent = await scope
            .WithCosts(RoutingGraph.Balance)
            .PathsBetween(4, 1)
            .MinimumAsync(cancellationToken);

        var range = await Record.ExceptionAsync(() => scope
            .WithCosts(RoutingGraph.Balance)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, finite.Outcome);
        Assert.Equal(5L, finite.Path!.Cost);
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, cycle.Outcome);
        Assert.False(cycle.TryGetPath(out var missing));
        Assert.Null(missing);
        Assert.Equal(0.3m, decimalFinite.Path!.Cost);
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, decimalCycle.Outcome);
        Assert.Equal(GraphSignedCostOutcome.NoRoute, absent.Outcome);
        Assert.IsType<GraphCostRangeException>(range);
    }

    /// <summary>Rejects hidden invalid costs before early success and applies only an explicit fallback.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task MinimumAsync_MissingAndNegativeCosts_RemainVisibleOutsideTheVisitedPrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, 0),
            RoutingConsumerSeed.Link(12, 5, 6));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = RoutingConsumerSeed.Scope(host);

        // WHY: Deliberate uncontrolled Host corruption tests read qualification independently of save validation.
        await host
            .Links
            .Where(row => row.Id == 12)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Cost, -1L)
                    .SetProperty(row => row.Fare, -0.1m)
                    .SetProperty(row => row.OptionalCost, (long?)null),
                cancellationToken);

        // Act
        var negative = await Record.ExceptionAsync(() => scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        var decimalNegative = await Record.ExceptionAsync(() => scope
            .WithCosts(RoutingGraph.Fare)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        var missing = await Record.ExceptionAsync(() => scope
            .WithCosts(RoutingGraph.Optional)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        var structuralCount = await scope.Edges.LongCountAsync(cancellationToken);
        var fallback = await scope
            .WithCosts(RoutingGraph.Fallback)
            .PathsBetween(5, 6)
            .MinimumAsync(cancellationToken);

        var admitted = await scope
            .WhereTraversalEdges(edge => edge.Key == 11)
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphCostFailureReason.NegativeValue,
            Assert.IsType<GraphCostContractException>(negative)
                .CostReason);

        Assert.Equal(
            GraphCostFailureReason.NegativeValue,
            Assert.IsType<GraphCostContractException>(decimalNegative)
                .CostReason);

        Assert.Equal(
            GraphCostFailureReason.MissingValue,
            Assert.IsType<GraphCostContractException>(missing)
                .CostReason);

        Assert.Equal(2L, structuralCount);
        Assert.Equal(7L, fallback.Path!.Cost);
        Assert.Equal(0L, admitted.Path!.Cost);
    }

    /// <summary>Preserves no-op versions, rejects stale conditions and leaves commit ownership with the Host.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task SetAsync_TypedCostSetters_PreserveExactValuesVersionsAndOuterRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        var original = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var imported = writer.ImportEdgeVersion(original.Export());

        // Act
        var noop = await writer
            .Edge(11)
            .IfVersion(imported)
            .WithCosts(RoutingGraph.Cost)
            .SetAsync(1L, cancellationToken);

        var same = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        await writer
            .Edge(11)
            .IfVersion(imported)
            .WithCosts(RoutingGraph.Cost)
            .SetAsync(9007199254740993L, cancellationToken);

        await new RoutingService(host).SetFareAsync(11, 0.1234567890123456789m, cancellationToken);
        await writer
            .Edge(11)
            .WithCosts(RoutingGraph.Balance)
            .SetAsync(-9L, cancellationToken);

        await writer
            .Edge(11)
            .WithCosts(RoutingGraph.Adjustment)
            .SetAsync(-0.125m, cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(imported)
            .WithCosts(RoutingGraph.Cost)
            .SetAsync(9007199254740993L, cancellationToken));

        var updated = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        var restored = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, noop.Outcome);
        Assert.Equal(original.Export(), same.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(9007199254740993L, updated.Cost);
        Assert.Equal(0.1234567890123456789m, updated.Fare);
        Assert.Equal(-9L, updated.Balance);
        Assert.Equal(-0.125m, updated.Adjustment);
        Assert.Equal(1L, restored.Cost);
        Assert.Equal(1m, restored.Fare);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Separates explicit unknown exploration, exact budget failure and original cancellation.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task InspectSupport_SupportBudgetAndCancellation_ShareTheSelectedPublicRequest(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = RoutingConsumerSeed
            .Scope(host)
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 0,
                });

        var query = scope
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var support = query.InspectSupport();
        var explored = await query.ExploreMinimumAsync(cancellationToken);
        var exact = await Record.ExceptionAsync(() => query.MinimumAsync(cancellationToken));
        var cancellation = await Record.ExceptionAsync(() => query.MinimumAsync(canceled.Token));
        var clean = await RoutingConsumerSeed
            .Scope(host)
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.NotEqual(GraphSupportStatus.Unsupported, support.Status);
        Assert.False(explored.IsComplete);
        Assert.Null(explored.ProvenResult);
        Assert.IsType<GraphBudgetExceededException>(exact);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false)
                .CancellationToken);

        Assert.Equal(1L, clean.Path!.Cost);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Projects only winning exact totals after signed paths cancel out-of-range intermediate sums.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task MinimumAsync_SignedIntermediateOverflowCancellation_PreservesExactFinalLongAndDecimal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, balance: long.MaxValue, adjustment: decimal.MaxValue),
            RoutingConsumerSeed.Link(12, 2, 3, balance: long.MaxValue, adjustment: decimal.MaxValue),
            RoutingConsumerSeed.Link(13, 3, 4, balance: long.MinValue, adjustment: decimal.MinValue));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var integer = await scope
            .WithCosts(RoutingGraph.Balance)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(RoutingGraph.Adjustment)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(9223372036854775806L, integer.Path!.Cost);
        Assert.Equal(decimal.MaxValue, fraction.Path!.Cost);
        Assert.Equal(new long[] { 11, 12, 13 }, integer.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(new long[] { 11, 12, 13 }, fraction.Path.Path.Select(step => step.Edge.Key));
    }
}
