namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Fact]
    public void GraphLabelReferenceMap_MapAndParentCleanup_DoNotCheckpointTheCanceledOperation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellation.Token);

        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var parent = Create(arena, 1);
        var reservation = arena.Reserve(parent);
        var child = arena.Commit(in reservation, new Payload(2));
        arena.CaptureRelease(parent, null);
        map.Put(2, child);
        arena.CaptureRelease(child, null);
        cancellation.Cancel();

        // Act
        var error = Record.Exception(map.Dispose);

        // Assert
        Assert.Null(error);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
