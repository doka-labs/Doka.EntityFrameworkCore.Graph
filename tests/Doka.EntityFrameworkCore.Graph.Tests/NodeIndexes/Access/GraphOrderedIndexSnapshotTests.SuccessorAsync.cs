namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>A required absent reference is distinct from an existing node without a neighbor.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessorAsync_MissingAndForeignReferences_AreRejected(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var missing = new NodeReference<int, long>(fixture.Graph, 99);
        var foreign = new NodeReference<int, long>(new GraphReference<int>(fixture.Graph.Domain!, 2), 2);

        // Act
        var absent = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.SuccessorAsync(missing, cancellationToken));

        var wrongGraph = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.PredecessorAsync(foreign, cancellationToken));

        var firstPredecessor = await fixture.Snapshot.PredecessorAsync(
            new NodeReference<int, long>(fixture.Graph, 1),
            cancellationToken);

        // Assert
        Assert.IsType<KeyNotFoundException>(absent);
        Assert.IsType<ArgumentException>(wrongGraph);
        Assert.Null(firstPredecessor);
    }
}
