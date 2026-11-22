namespace Doka.Graph.Tests;

public sealed class DijkstraSearchTests
{
    [Fact]
    public async Task MinimumCostAsync_ExactDecimalCostTie_PrefersTheSingleOriginalEdge()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, 0.1m),
                new CostTestEdge<int, decimal>(2, 1, 2, 0.2m),
                new CostTestEdge<int, decimal>(3, 0, 2, 0.3m),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForDecimal(source)
            .MinimumCostAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(0.3m, result.Path!.Cost);
        Assert.Equal(1, result.Path.Count);
        Assert.Equal(3, result.Path.Path[0].Edge.Key);
        Assert.Equal(0, source.StructuralOpenCalls);
        Assert.Equal(1, source.QualificationCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_StaleQueuedVersions_DoNotExpandOrReplaceTheStableWinningWitness()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, 10),
                new CostTestEdge<int, long>(2, 0, 2, 1),
                new CostTestEdge<int, long>(3, 2, 1, 1),
                new CostTestEdge<int, long>(4, 1, 3, 100),
            ]);

        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 1000,
            MaxExaminedTransitions = 1000,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                3,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(102, result.Path!.Cost);
        Assert.Equal(3, result.Path.Count);
        Assert.Equal(2, result.Path.Path[0].Edge.Key);
        Assert.Equal(3, result.Path.Path[1].Edge.Key);
        Assert.Equal(4, result.Path.Path[2].Edge.Key);
        Assert.Equal(3, source.CostOpenCalls);
        Assert.Equal(8, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumCostAsync_CompleteQualification_RejectsAHiddenInvalidAlternativeBeforeEarlyTarget(
        bool missing
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 2, 1),
                new CostTestEdge<int, long>(2, 0, 1, 10),
                new CostTestEdge<int, long>(3, 1, 2, -100, !missing),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .MinimumCostAsync(
                    0,
                    2,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var contract = Assert.IsType<GraphCostContractException>(error);
        Assert.Equal(
            missing
                ? GraphCostFailureReason.MissingValue
                : GraphCostFailureReason.NegativeValue,
            contract.CostReason);

        Assert.Equal(GraphErrorCode.InvalidData, contract.Code);
        Assert.Equal(3, source.QualificationExaminations);
        Assert.Equal(0, source.CostOpenCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_MissingRequiredTarget_IsDistinctEvenWhenTheStartIsExcluded()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>([0], []);
        source.Exclude(0);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .MinimumCostAsync(
                    0,
                    99,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphReferenceException>(error);
        Assert.Equal(2, source.InspectCalls);
        Assert.Equal(0, source.QualificationCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_IsolatedAdmittedSelf_HasAQualifiedEmptyZeroRoute()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>([0], []);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                0,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(0, result.Path!.Cost);
        Assert.Equal(0, result.Path.Count);
        Assert.Equal(0, result.Path.Path.Start.Key);
        Assert.Equal(result.Path.Path.Start, result.Path.Path.End);
        Assert.Equal(1, source.QualificationCalls);
        Assert.Equal(0, source.CostOpenCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_CompletedDisconnectedSearch_ProvesNoRoute()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>([0, 1], []);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Path);
    }

    [Fact]
    public async Task MinimumCostAsync_QualifiedAliases_ProduceCanonicalEndpointsWithoutPerEdgeInspection()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<string, long>(
            ["USER", "GROUP"],
            [new CostTestEdge<string, long>(1, "user", "group", 2)],
            comparer: StringComparer.OrdinalIgnoreCase);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                "uSeR",
                "gRoUp",
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("USER", result.Path!.Path.Start.Key);
        Assert.Equal("GROUP", result.Path.Path.End.Key);
        Assert.Equal("USER", result.Path.Path[0].Edge.Source);
        Assert.Equal("GROUP", result.Path.Path[0].Edge.Target);
        Assert.Equal(2, source.InspectCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_ReverseMixedPath_KeepsEachOriginalEdgeAndItsStoredOrientation()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(7, 0, 1, 2),
                new CostTestEdge<int, long>(8, 1, 2, 3, Kind: EdgeKind.Undirected),
            ],
            new GraphRules(GraphKind.Mixed, true, true));

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                2,
                0,
                GraphTraversalDirection.Reverse,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, result.Path!.Cost);
        Assert.Equal(8, result.Path.Path[0].Edge.Key);
        Assert.Equal(7, result.Path.Path[1].Edge.Key);
        Assert.True(result.Path.Path[0].IsReversed);
        Assert.True(result.Path.Path[1].IsReversed);
        Assert.Equal(1, result.Path.Path[0].Edge.Source);
        Assert.Equal(2, result.Path.Path[0].Edge.Target);
    }

    [Fact]
    public async Task MinimumCostAsync_ParallelOriginals_KeepIndependentCostsAndIdentity()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [
                new CostTestEdge<int, long>(1, 0, 1, 7),
                new CostTestEdge<int, long>(2, 0, 1, 2),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, result.Path!.Cost);
        Assert.Equal(2, result.Path.Path[0].Edge.Key);
    }

    [Fact]
    public async Task MinimumCostAsync_ZeroCycles_CannotImproveTheMinimumHopTie()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 0),
                new CostTestEdge<int, long>(2, 1, 0, 0),
                new CostTestEdge<int, long>(3, 1, 2, 1),
                new CostTestEdge<int, long>(4, 0, 2, 1),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, result.Path!.Cost);
        Assert.Equal(1, result.Path.Count);
        Assert.Equal(4, result.Path.Path[0].Edge.Key);
    }

    [Fact]
    public async Task MinimumCostAsync_WinningLongTotalOutsideTheNativeRange_FailsDistinctly()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, long.MaxValue),
                new CostTestEdge<int, long>(2, 1, 2, 1),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .MinimumCostAsync(
                    0,
                    2,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphCostRangeException>(error);
    }

    [Fact]
    public async Task MinimumCostAsync_HostHardTransitionCap_AppliesBeforeQualificationExaminesAnEdge()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var traversal = GraphCostTraversal.ForLong(
            source,
            hardLimits: new GraphQueryOptions { MaxExaminedTransitions = 0 });

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await traversal.MinimumCostAsync(
                0,
                1,
                options: new GraphQueryOptions { MaxExaminedTransitions = 100 },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(0, source.QualificationExaminations);
        Assert.Equal(0, source.CostOpenCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_ExcludedIntermediate_DoesNotCreateACheapRoute()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 1),
                new CostTestEdge<int, long>(2, 1, 2, 1),
                new CostTestEdge<int, long>(3, 0, 2, 5),
            ]);

        source.Exclude(1);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, result.Path!.Cost);
        Assert.Equal(3, result.Path.Path[0].Edge.Key);
    }

    [Fact]
    public async Task
        ExploreMinimumCostAsync_Exploratory_StopTransfersAnAlreadyOwnedCandidateWithoutClaimingOptimality()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 3, 10),
                new CostTestEdge<int, long>(2, 0, 1, 1),
                new CostTestEdge<int, long>(3, 1, 2, 1),
                new CostTestEdge<int, long>(4, 2, 3, 1),
            ]);

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 5,
            MaxRetainedSearchStates = 1000,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumCostAsync(
                0,
                3,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.ProvenResult);
        Assert.Equal(10, result.Candidate!.Cost);
        Assert.Equal(1, result.Candidate.Count);
        Assert.Equal(1, result.Candidate.Path[0].Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task MinimumCostAsync_Exact_StopThrowsRatherThanReturningTheNonoptimalCandidate()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 2, 10),
                new CostTestEdge<int, long>(2, 0, 1, 1),
                new CostTestEdge<int, long>(3, 1, 2, 1),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .MinimumCostAsync(
                    0,
                    2,
                    options: new GraphQueryOptions { MaxExaminedTransitions = 4 },
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
    }
}
