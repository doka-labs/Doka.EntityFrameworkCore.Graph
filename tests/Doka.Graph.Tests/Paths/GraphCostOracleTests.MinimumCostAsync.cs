namespace Doka.Graph.Tests;

public sealed partial class GraphCostOracleTests
{
    [Theory]
    [MemberData(nameof(BidirectionalCandidateCases))]
    public async Task MinimumCostAsync_BidirectionalCandidates_MatchIndependentCostHopAndOrientationOracle(
        int code,
        int candidate,
        bool reverse
    )
    {
        // Arrange
        var edges = BuildEncoded(code, false);
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var start = reverse
            ? 2
            : 0;

        var target = reverse
            ? 0
            : 2;

        var expected = Enumerate(edges, start, target, direction);
        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2], edges);
        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100000 };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy)
                .MinimumCostAsync(
                    start,
                    target,
                    direction,
                    options,
                    TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy)
                .MinimumCostAsync(
                    start,
                    target,
                    direction,
                    options,
                    TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            expected.Outcome is ExpectedOutcome.Found
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, long>>(result.Path);
        Assert.Equal((long)expected.Cost, path.Cost);
        ValidateWitness(path.Path, edges, start, target, direction, expected);
    }

    [Theory]
    [MemberData(nameof(IndexedCandidateCases))]
    public async Task MinimumCostAsync_IndexedCandidates_MatchIndependentNonnegativeEnumeration(
        int code,
        bool compact
    )
    {
        // Arrange
        var edges = BuildEncoded(code, false);
        var expected = Enumerate(edges, 0, 2, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2], edges);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100000 };

        // Act
        var result = compact
            ? await GraphCostTraversal
                .ForCompactLong(
                    source,
                    strategy: GraphCostSearchStrategy.IndexedFrontier
                    | GraphCostSearchStrategy.CompactArithmetic)
                .MinimumCostAsync(
                    0,
                    2,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: GraphCostSearchStrategy.IndexedFrontier)
                .MinimumCostAsync(
                    0,
                    2,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            expected.Outcome is ExpectedOutcome.Found
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, long>>(result.Path);
        Assert.Equal((long)expected.Cost, path.Cost);
        ValidateWitness(path.Path, edges, 0, 2, GraphTraversalDirection.Forward, expected);
    }

    [Theory]
    [MemberData(nameof(NonnegativeCases))]
    public async Task MinimumCostAsync_NonnegativeLongResults_MatchIndependentSimplePathEnumeration(
        int code
    )
    {
        // Arrange
        var edges = BuildEncoded(code, false);
        var expected = Enumerate(edges, 0, 2, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2], edges);
        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var result = await traversal.MinimumCostAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            expected.Outcome is ExpectedOutcome.Found
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        Assert.Equal(1, source.QualificationCalls);
        Assert.Equal(edges.Length, source.QualificationExaminations);
        Assert.Equal(0, source.StructuralOpenCalls);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, long>>(result.Path);
        Assert.Equal((long)expected.Cost, path.Cost);
        ValidateWitness(path.Path, edges, 0, 2, GraphTraversalDirection.Forward, expected);
    }

    [Theory]
    [MemberData(nameof(NonnegativeCases))]
    public async Task MinimumCostAsync_NonnegativeDecimalResults_MatchIndependentSimplePathEnumeration(
        int code
    )
    {
        // Arrange
        var coefficients = BuildEncoded(code, false);
        var expected = Enumerate(coefficients, 0, 2, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, decimal>([0, 1, 2], DecimalEdges(coefficients));
        var traversal = GraphCostTraversal.ForDecimal(source);

        // Act
        var result = await traversal.MinimumCostAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            expected.Outcome is ExpectedOutcome.Found
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        Assert.Equal(1, source.QualificationCalls);
        Assert.Equal(coefficients.Length, source.QualificationExaminations);
        Assert.Equal(0, source.StructuralOpenCalls);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, decimal>>(result.Path);
        Assert.Equal((decimal)expected.Cost / 10m, path.Cost);
        ValidateWitness(path.Path, coefficients, 0, 2, GraphTraversalDirection.Forward, expected);
    }
}
