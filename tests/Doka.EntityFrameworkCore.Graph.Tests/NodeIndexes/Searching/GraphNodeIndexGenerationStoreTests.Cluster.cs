namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Tied points require the complete tie order without one native request per point.</summary>
    [Theory]
    [InlineData(63, 2)]
    [InlineData(255, 5)]
    public async Task NearestAsync_IdenticalPoints_BatchesOrdinalReads(
        int count,
        int commands
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var trace = new IndexReadTrace();
        await using var fixture = await Fixture.CreateAsync(new GraphQueryOptions(), cancellationToken, trace);
        var generation = Guid.NewGuid();
        var rows = new GraphNodeIndexStoredNode<long>[count];

        for (var index = 0; index < rows.Length; index++)
        {
            var left = 2 * index + 1;
            var right = left + 1;
            rows[index] = new GraphNodeIndexStoredNode<long>(
                index,
                rows.Length - index,
                0,
                left < rows.Length
                    ? left
                    : null,
                right < rows.Length
                    ? right
                    : null,
                0,
                0,
                [0],
                [],
                rows.Length - index,
                1);
        }

        await fixture.Store.WriteGenerationAsync(generation, 0, rows.Length, Rows(rows), cancellationToken);
        var search = Search(fixture, new GraphNodeIndexStoredGeneration(generation, 0, rows.Length));
        trace.Reads.Clear();

        // Act
        var nearest = await search.NearestAsync(new double[] { 0 }, 1, cancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(nearest)
                .Node.Key);

        Assert.Equal(commands, trace.Reads.Count);
        var ledger = Assert
            .IsType<GraphExecutionObservations>(fixture.Session.Execution.Observations)
            .Capture();

        Assert.Equal(GraphObservationInvalidity.None, ledger.Invalidity);
        Assert.Equal(0, ledger.ObservedRetained);
    }
}
