namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Fact]
    public void CaptureClear_Clear_ContinuesAfterAStaleAliasFaultAndPreservesItsIndependentPrimary()
    {
        // Arrange
        var execution = CreateScope(4);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var first = Create(arena, 1);
        var second = Create(arena, 2);
        map.Put(1, first);
        map.Put(2, second);
        arena.CaptureRelease(first, null);
        arena.CaptureRelease(second, null);

        // WHY: Deliberately releasing an alias owned by the map injects a stale-owner fault without padded counters.
        arena.CaptureRelease(first, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureClear(primary);

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var secondRetired = Record.Exception(() => { _ = arena.Borrow(second); });

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, errors);
        Assert.Contains(errors, failure => failure is InvalidOperationException);
        Assert.True(map.CleanupFailed);
        Assert.IsType<InvalidOperationException>(secondRetired);
        Assert.Empty(map);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureClear_Clear_CanRepublishWhileDisposeRejectsNewOwnershipBeforeAcquisition()
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var label = Create(arena, 1);
        map.Put(1, label);

        // Act
        var clear = map.CaptureClear(null);
        map.Put(2, label);
        var republished = map[2];
        map.Dispose();
        map.Dispose();
        var error = Record.Exception(() => map.Put(3, label));
        var retained = execution.RetainedRecords;
        arena.CaptureRelease(label, null);

        // Assert
        Assert.Null(clear);
        Assert.Equal(label, republished);
        Assert.IsType<ObjectDisposedException>(error);
        Assert.Equal(1, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
