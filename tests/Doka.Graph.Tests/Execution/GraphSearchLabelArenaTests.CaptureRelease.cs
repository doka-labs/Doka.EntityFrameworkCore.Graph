namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    [Fact]
    public void CaptureRelease_RetiredSlots_RejectBorrowAndReuseOnlyAfterTheLastIndependentAliasReleases()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var first = Create(arena, "first");
        arena.AddReference(first);
        arena.CaptureRelease(first, null);
        var second = Create(arena, "second");
        var firstValue = arena.Borrow(first)
            .Value;

        // Act
        arena.CaptureRelease(first, null);

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var retired = Record.Exception(() => { _ = arena.Borrow(first); });
        var reused = Create(arena, "replacement");
        var newValue = arena.Borrow(reused)
            .Value;

        arena.CaptureRelease(second, null);
        arena.CaptureRelease(reused, null);

        // Assert
        Assert.NotEqual(first, second);
        Assert.Equal("first", firstValue);
        Assert.IsType<InvalidOperationException>(retired);
        Assert.Equal(first, reused);
        Assert.Equal("replacement", newValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRelease_DeepParentRetirement_IsIterativeAndReturnsEveryActualLiveRecord()
    {
        // Arrange
        const int depth = 100_000;
        var execution = Scope(depth);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var leaf = Create(arena, "root");

        for (var index = 1; index < depth; index++)
        {
            var child = Create(arena, "child", leaf);
            arena.CaptureRelease(leaf, null);
            leaf = child;
        }

        var retained = execution.RetainedRecords;

        // Act
        var cleanup = arena.CaptureRelease(leaf, null);

        // Assert
        Assert.Equal(depth, retained);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRelease_AStale_ReleasePreservesPrimaryAndCleanupObjectsWithoutHidingTheFault()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var index = Create(arena, "retired");
        arena.CaptureRelease(index, null);
        var primary = new IOException("primary");

        // Act
        var error = arena.CaptureRelease(index, primary);

        // Assert
        var errors = Assert.IsType<AggregateException>(error)
            .InnerExceptions;

        Assert.Same(primary, errors[0]);
        Assert.IsType<InvalidOperationException>(errors[1]);
        Assert.True(arena.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
