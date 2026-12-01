namespace Doka.Graph.Tests;

public sealed partial class GraphWeightedCandidateTests
{
    [Theory]
    [MemberData(nameof(NonnegativeStrategies))]
    public async Task MinimumCostAsync_RepeatedImprovements_RetainTheExactHopWinnerAndReportWholeSearchDiagnostics(
        int candidate
    )
    {
        // Arrange
        List<CostTestEdge<int, long>> edges = [];

        for (var index = 1; index <= 20; index++)
        {
            edges.Add(new CostTestEdge<int, long>(index, 0, index, index));
            edges.Add(new CostTestEdge<int, long>(100 + index, index, 21, 100 - 2 * index));
        }

        var source = new GraphCostReadSourceFixture<int, long>(
            Enumerable
                .Range(0, 22)
                .ToArray(),
            edges);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 100000,
            MaxExaminedTransitions = 100000,
        };

        var observations = new GraphExecutionObservations();
        var diagnostics = new GraphCostDiagnostics { Observations = observations };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy, diagnostics: diagnostics)
                .MinimumCostAsync(
                    0,
                    21,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy, diagnostics: diagnostics)
                .MinimumCostAsync(
                    0,
                    21,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        var measured = observations.Capture();

        // Assert
        Assert.Equal(80L, result.Path!.Cost);
        Assert.Equal(s_expectedEdgeKeysTwentyAndOneTwenty, result.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    strategy = strategy.ToString(),
                    nodes = 22,
                    originalEdges = edges.Count,
                    source.CostOpenCalls,
                    source.CostReadCalls,
                    source.ProjectedRows,
                    source.QualificationExaminations,
                    source.LastExecution.ExaminedTransitions,
                    source.LastExecution.PeakRetainedRecords,
                    source.LastExecution.RetainedRecords,
                    diagnostics.ExactValueBytes,
                    diagnostics.LabelPayloadBytes,
                    diagnostics.PriorityBytes,
                    measured.ObservedPeak,
                    capacities = measured.Capacities.ToArray(),
                    temporaryDatabaseRows = 0,
                    persistentDerivedRows = 0,
                }));
    }
}
