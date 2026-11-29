namespace Doka.Graph.Tests;

/// <summary>Checks concrete undirected attempts separately from projection and visited-node deduplication.</summary>
public sealed class GraphTraversalAttemptTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ReachableAsync_ReturningOverTheSameUndirectedOriginal_RequiresAnotherAttempt(
        int limit,
        bool completes
    )
    {
        // Arrange
        var source = Source();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = limit,
            MaxRetainedSearchStates = 1000,
        };

        IReadOnlyList<NodeReference<string, int>>? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            result = await traversal.ReachableAsync(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken);
        });

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(limit, source.LastExecution.ExaminedTransitions);
        Assert.Equal(2, source.OpenCalls);
        Assert.Equal(2, source.ProjectedRows);

        if (completes)
        {
            Assert.Null(failure);
            Assert.NotNull(result);
            Assert.Equal(
                1,
                Assert.Single(result)
                    .Key);
        }
        else
        {
            Assert.Null(result);
            Assert.Equal(
                GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);
        }
    }

    [Fact]
    public async Task OpenEdgesAsync_ProjectingAnUnchargedUndirectedRow_ConsumesNoTransition()
    {
        // Arrange
        var source = Source();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 1000,
            },
            TestContext.Current.CancellationToken);

        int projected;
        int edge;
        bool charged;
        long? workAfterProjection;

        // Act
        await using (var cursor = await source.OpenEdgesAsync(
            0,
            GraphTraversalDirection.Forward,
            execution,
            TestContext.Current.CancellationToken))
        {
            using var batch = await cursor.ReadAsync(TestContext.Current.CancellationToken);
            projected = batch!.Count;
            edge = batch[0].EdgeKey;
            charged = batch[0].ExaminationAlreadyCharged;
            workAfterProjection = execution.ExaminedTransitions;
        }

        // Assert
        Assert.Equal(1, projected);
        Assert.Equal(11, edge);
        Assert.False(charged);
        Assert.Equal(0, workAfterProjection);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    /// <summary>Declares one original; this fixture does not implement or qualify optimized query prefetch.</summary>
    private static GraphReadSourceFixture<int> Source() => new(
        [0, 1],
        [new TestEdge<int>(11, 0, 1, EdgeKind.Undirected)],
        new GraphRules(GraphKind.Undirected))
    {
        BatchSize = 1,
    };
}
