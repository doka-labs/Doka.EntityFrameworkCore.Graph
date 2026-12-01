namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    [Fact]
    public void Create_ObservedAliases_BorrowOnlyScalarMetadataAndDoNotDuplicateThePayloadBudget()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        var root = Create(arena, "root");
        var child = Create(arena, "child", root);
        arena.CaptureRelease(root, null);
        arena.AddReference(child);
        var metadataFound = arena.TryObserveSlot(child, out var metadata);
        var summary = arena.Observe();
        var held = observations.Capture();
        arena.CaptureRelease(child, null);
        var stillLive = arena.Borrow(child)
            .Value;

        arena.CaptureRelease(child, null);
        arena.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.True(metadataFound);
        Assert.Equal(root, metadata.Parent);
        Assert.Equal(2, metadata.References);
        Assert.Equal(2, summary.LivePayloads);
        Assert.Equal(3, summary.LiveReferences);
        Assert.Equal(1, summary.MaximumParentDepth);
        Assert.Equal("child", stillLive);
        GraphExecutionObservationsTests.AssertLedger(held, 2, 2);
        Assert.Equal(
            2,
            held.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        GraphExecutionObservationsTests.AssertLedger(final, 0, 2);
        Assert.Equal(2, final.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(4, final.Work(GraphObservationMetric.AliasAcquisitions));
        Assert.Equal(4, final.Work(GraphObservationMetric.AliasReleases));
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Create_UnobservedArenaAndMap_KeepTheirSemanticOwnersWithoutCreatingDiagnosticViews()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var map = new GraphLabelReferenceMap<string, Payload>(arena, StringComparer.Ordinal);

        // Act
        var index = Create(arena, "root");
        map.Put("root", index);
        var arenaSummary = arena.Observe();
        var mapSummary = map.Observe();
        var slotFound = arena.TryObserveSlot(index, out _);
        var indexFound = map.ContainsObservedIndex(index);
        var semanticCount = map.Count;
        var semanticValue = arena.Borrow(index)
            .Value;

        var observedSlots = arena.ObservedSlotCount;
        map.Dispose();
        var cleanup = arena.CaptureRelease(index, null);
        arena.Dispose();

        // Assert
        Assert.Null(execution.Observations);
        Assert.Equal(default, arenaSummary);
        Assert.Equal(default, mapSummary);
        Assert.False(slotFound);
        Assert.False(indexFound);
        Assert.Equal(0, observedSlots);
        Assert.Equal(1, semanticCount);
        Assert.Equal("root", semanticValue);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(2, execution.PeakRetainedRecords);
    }

    [Fact]
    public void Create_ObservedParentScanningAndIterativeRetirement_AccountForTheActualDeepChain()
    {
        // Arrange
        const int depth = 32;
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = depth },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        var leaf = Create(arena, "root");

        for (var index = 1; index < depth; index++)
        {
            var next = Create(arena, "child", leaf);
            arena.CaptureRelease(leaf, null);
            leaf = next;
        }

        var summary = arena.Observe();
        var cleanup = arena.CaptureRelease(leaf, null);
        arena.Dispose();
        var snapshot = observations.Capture();

        // Assert
        Assert.Equal(depth, summary.LivePayloads);
        Assert.Equal(depth, summary.LiveReferences);
        Assert.Equal(depth - 1, summary.MaximumParentDepth);
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.LabelCommits));
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(depth, snapshot.Work(GraphObservationMetric.ArenaPayloadClears));
        Assert.Equal(
            depth * (depth - 1) / 2,
            snapshot.Work(GraphObservationMetric.ObservationParentLinksScanned));

        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, depth);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
