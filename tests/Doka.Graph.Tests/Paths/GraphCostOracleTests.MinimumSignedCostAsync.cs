namespace Doka.Graph.Tests;

public sealed partial class GraphCostOracleTests
{
    [Theory]
    [MemberData(nameof(SignedCandidateCases))]
    public async Task MinimumSignedCostAsync_SignedCandidates_MatchIndependentCycleAndPathEnumeration(
        int code,
        int candidate,
        bool self
    )
    {
        // Arrange
        var edges = BuildEncoded(code, true);
        var target = self
            ? 0
            : 2;

        var expected = Enumerate(edges, 0, target, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2], edges);
        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100000 };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    target,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    target,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ToSignedOutcome(expected.Outcome), result.Outcome);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, long>>(result.Path);
        Assert.Equal((long)expected.Cost, path.Cost);
        ValidateWitness(path.Path, edges, 0, target, GraphTraversalDirection.Forward, expected);
    }

    [Theory]
    [MemberData(nameof(SignedCases))]
    public async Task MinimumSignedCostAsync_SignedLongResults_MatchIndependentCycleAndPathEnumeration(
        int code,
        bool self
    )
    {
        // Arrange
        var edges = BuildEncoded(code, true);
        var target = self
            ? 0
            : 2;

        var expected = Enumerate(edges, 0, target, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, long>([0, 1, 2], edges);
        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var result = await traversal.MinimumSignedCostAsync(
            0,
            target,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ToSignedOutcome(expected.Outcome), result.Outcome);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, long>>(result.Path);
        Assert.Equal((long)expected.Cost, path.Cost);
        ValidateWitness(path.Path, edges, 0, target, GraphTraversalDirection.Forward, expected);
        Assert.Equal(0, source.QualificationCalls);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [MemberData(nameof(SignedCases))]
    public async Task MinimumSignedCostAsync_SignedDecimalResults_MatchIndependentCoefficientEnumeration(
        int code,
        bool self
    )
    {
        // Arrange
        var coefficients = BuildEncoded(code, true);
        var edges = DecimalEdges(coefficients);
        var target = self
            ? 0
            : 2;

        var expected = Enumerate(coefficients, 0, target, GraphTraversalDirection.Forward);
        var source = new GraphCostReadSourceFixture<int, decimal>([0, 1, 2], edges);
        var traversal = GraphCostTraversal.ForDecimal(source);

        // Act
        var result = await traversal.MinimumSignedCostAsync(
            0,
            target,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ToSignedOutcome(expected.Outcome), result.Outcome);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, decimal>>(result.Path);
        Assert.Equal((decimal)expected.Cost / 10m, path.Cost);
        ValidateWitness(path.Path, coefficients, 0, target, GraphTraversalDirection.Forward, expected);
        Assert.Equal(0, source.QualificationCalls);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [MemberData(nameof(OrientationCases))]
    public async Task MinimumSignedCostAsync_SignedLongMixedAnd_ReverseWitnessesMatchOriginalRelations(
        int scenario,
        bool reverse
    )
    {
        // Arrange
        var (edges, kind) = BuildOrientation(scenario);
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
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            edges,
            new GraphRules(kind, true, true));

        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var result = await traversal.MinimumSignedCostAsync(
            start,
            target,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ToSignedOutcome(expected.Outcome), result.Outcome);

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
    [MemberData(nameof(OrientationCases))]
    public async Task MinimumSignedCostAsync_SignedDecimalMixedAnd_ReverseWitnessesMatchOriginalRelations(
        int scenario,
        bool reverse
    )
    {
        // Arrange
        var (coefficients, kind) = BuildOrientation(scenario);
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var start = reverse
            ? 2
            : 0;

        var target = reverse
            ? 0
            : 2;

        var expected = Enumerate(coefficients, start, target, direction);
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2],
            DecimalEdges(coefficients),
            new GraphRules(kind, true, true));

        var traversal = GraphCostTraversal.ForDecimal(source);

        // Act
        var result = await traversal.MinimumSignedCostAsync(
            start,
            target,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ToSignedOutcome(expected.Outcome), result.Outcome);

        if (expected.Outcome is not ExpectedOutcome.Found)
        {
            Assert.Null(result.Path);

            return;
        }

        var path = Assert.IsType<GraphCostPath<string, int, int, decimal>>(result.Path);
        Assert.Equal((decimal)expected.Cost / 10m, path.Cost);
        ValidateWitness(path.Path, coefficients, start, target, direction, expected);
    }
}
