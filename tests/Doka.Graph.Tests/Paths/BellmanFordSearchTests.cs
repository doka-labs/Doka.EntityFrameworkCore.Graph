namespace Doka.Graph.Tests;

public sealed class BellmanFordSearchTests
{
    [Fact]
    public async Task
        MinimumSignedCostAsync_ATargetRelevantNegativeCycleOutsideSourceReachability_DoesNotRemoveTheMinimum()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 3, 5),
                new CostTestEdge<int, long>(2, 1, 2, -2),
                new CostTestEdge<int, long>(3, 2, 1, 1),
                new CostTestEdge<int, long>(4, 2, 3, 0),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(5, result.Path!.Cost);
        Assert.Equal(1, result.Path.Count);
        Assert.Equal(1, result.Path.Path[0].Edge.Key);
        Assert.Equal(0, source.QualificationCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumSignedCostAsync_OnlyASourceReachableCycleThat_CanReachTheTargetRemovesAFiniteMinimum(
        bool connectCycle
    )
    {
        // Arrange
        var edges = new List<CostTestEdge<int, long>>
        {
            new(1, 0, 1, 1),
            new(2, 1, 4, 1),
            new(3, 0, 2, 1),
            new(4, 2, 3, -2),
            new(5, 3, 2, 1),
        };

        if (connectCycle)
        {
            edges.Add(new CostTestEdge<int, long>(6, 3, 4, 0));
        }

        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2, 3, 4], edges);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                4,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            connectCycle
                ? GraphSignedCostOutcome.NoFiniteMinimum
                : GraphSignedCostOutcome.Found,
            result.Outcome);

        if (connectCycle)
        {
            Assert.Null(result.Path);
        }
        else
        {
            Assert.Equal(2, result.Path!.Cost);
            Assert.Equal(2, result.Path.Count);
        }

        Assert.Equal(0, source.QualificationCalls);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_A_ReturnCycleCanRemoveTheMinimumForASelfQuery()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [
                new CostTestEdge<int, long>(1, 0, 1, -2),
                new CostTestEdge<int, long>(2, 1, 0, 1),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                0,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, result.Outcome);
        Assert.Null(result.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumSignedCostAsync_NegativeSelfLoopAndUndirected_ReturnAreRelevantNegativeCycles(
        bool undirected
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [
                new CostTestEdge<int, long>(
                    1,
                    0,
                    undirected
                        ? 1
                        : 0,
                    -1,
                    Kind: undirected
                        ? EdgeKind.Undirected
                        : EdgeKind.Directed),
            ],
            new GraphRules(GraphKind.Mixed, true, true));

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                0,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, result.Outcome);
        Assert.Null(result.Path);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_LargeLongPrefix_CanCompensateBeforeTheWinningProjection()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, long.MaxValue),
                new CostTestEdge<int, long>(2, 1, 2, 1),
                new CostTestEdge<int, long>(3, 2, 3, -long.MaxValue),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(1, result.Path!.Cost);
        Assert.Equal(3, result.Path.Count);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_ADecimalFraction_SurvivesAnOtherwiseUnrepresentablePrefix()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, decimal.MaxValue),
                new CostTestEdge<int, decimal>(2, 1, 2, 0.1m),
                new CostTestEdge<int, decimal>(3, 2, 3, -decimal.MaxValue),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForDecimal(source)
            .MinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(0.1m, result.Path!.Cost);
        Assert.Equal(3, result.Path.Count);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_ATinyNegativeCycleContribution_CannotBeRoundedAway()
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, large),
                new CostTestEdge<int, decimal>(2, 1, 2, -large),
                new CostTestEdge<int, decimal>(3, 2, 0, -tiny),
                new CostTestEdge<int, decimal>(4, 0, 3, 0),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForDecimal(source)
            .MinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, result.Outcome);
        Assert.Null(result.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumSignedCostAsync_MissingCosts_CannotDisappearFromTheUnweightedRelevanceRelation(
        bool unreachableAncestor
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 2, 10),
                new CostTestEdge<int, long>(
                    2,
                    unreachableAncestor
                        ? 1
                        : 0,
                    1,
                    0,
                    HasCost: false),
                new CostTestEdge<int, long>(3, 1, 2, 1),
            ]);

        GraphSignedCostResult<string, int, int, long>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            result = await GraphCostTraversal
                .ForLong(source)
                .MinimumSignedCostAsync(
                    0,
                    2,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        if (unreachableAncestor)
        {
            Assert.Null(error);
            Assert.Equal(GraphSignedCostOutcome.Found, result!.Outcome);
            Assert.Equal(10, result.Path!.Cost);
        }
        else
        {
            var contract = Assert.IsType<GraphCostContractException>(error);
            Assert.Equal(GraphCostFailureReason.MissingValue, contract.CostReason);
        }

        Assert.Equal(0, source.QualificationCalls);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_MissingCostOutsideTheTargetRelevantRegion_IsNotRequired()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 2, 2),
                new CostTestEdge<int, long>(2, 0, 1, 0, HasCost: false),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(2, result.Path!.Cost);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_AnUnrepresentableWinningCost_CannotSelectAWorseRepresentableAlternative()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 2, 0),
                new CostTestEdge<int, long>(2, 0, 1, long.MinValue),
                new CostTestEdge<int, long>(3, 1, 2, -1),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .MinimumSignedCostAsync(
                    0,
                    2,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphCostRangeException>(error);
    }

    [Fact]
    public async Task ExploreMinimumSignedCostAsync_UnrepresentableProvisionalTarget_DoesNotPreventALaterExactWinner()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, long.MaxValue),
                new CostTestEdge<int, long>(2, 0, 2, 0),
                new CostTestEdge<int, long>(3, 1, 3, 1),
                new CostTestEdge<int, long>(4, 2, 3, 0),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(GraphSignedCostOutcome.Found, result.ProvenResult!.Outcome);
        Assert.Equal(0, result.ProvenResult.Path!.Cost);
        Assert.Equal(2, result.ProvenResult.Path.Count);
        Assert.Same(result.ProvenResult.Path, result.Candidate);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task ExploreMinimumSignedCostAsync_Shared_WorkStopDuringRelevanceOrRoundsRemainsUnknown(
        long limit,
        bool hasCandidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 1),
                new CostTestEdge<int, long>(2, 1, 2, 1),
            ]);

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = limit,
            MaxRetainedSearchStates = 1000,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumSignedCostAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.ProvenResult);
        Assert.Equal(hasCandidate, result.Candidate is not null);

        if (hasCandidate)
        {
            Assert.Equal(2, result.Candidate!.Cost);
            Assert.Equal(2, result.Candidate.Count);
        }

        Assert.Equal(limit, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_Completed_ReverseExclusionProvesNoRouteWithoutReadingCosts()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [new CostTestEdge<int, long>(1, 1, 2, -1)]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumSignedCostAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Path);
        Assert.Equal(0, source.CostOpenCalls);
        Assert.True(source.StructuralOpenCalls > 0);
    }

    [Fact]
    public async Task MinimumSignedCostAsync_ReverseSignedPath_RetainsOriginalDirectedIdentities()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, 3m),
                new CostTestEdge<int, decimal>(2, 1, 2, -1m),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForDecimal(source)
            .MinimumSignedCostAsync(
                2,
                0,
                GraphTraversalDirection.Reverse,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2m, result.Path!.Cost);
        Assert.Equal(2, result.Path.Path[0].Edge.Key);
        Assert.Equal(1, result.Path.Path[1].Edge.Key);
        Assert.True(result.Path.Path[0].IsReversed);
        Assert.Equal(1, result.Path.Path[0].Edge.Source);
        Assert.Equal(2, result.Path.Path[0].Edge.Target);
    }
}
