namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public void Dispose_DisposedBatch_RejectsReadsAndRepeatedDisposalDoesNotReleaseTwice()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, string>(scope, 1);
        batch.Append("neighbor", "edge", EdgeKind.Directed);

        // Act
        batch.Dispose();
        batch.Dispose();
        var failure = Record.Exception(() => batch.Count);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
