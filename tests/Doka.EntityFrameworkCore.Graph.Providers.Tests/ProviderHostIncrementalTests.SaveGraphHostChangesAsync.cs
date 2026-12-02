namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostIncrementalTests
{
    /// <summary>The same local transition executes the same native command work at different graph sizes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task SaveGraphHostChangesAsync_LocalHost_SaveNativeCommandCountDoesNotGrowWithUnrelatedPopulation(
        string target,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var small = await ArrangeAsync(target, operation, 8, cancellationToken);
        await using var large = await ArrangeAsync(target, operation, 40, cancellationToken);
        var smallBefore = small.Probe.Capture();
        var largeBefore = large.Probe.Capture();

        // Act
        var smallSaved = await small.Host.SaveGraphHostChangesAsync(small.Host.SaveChangesAsync, cancellationToken);
        var smallWork = small
            .Probe
            .Capture()
            .Since(smallBefore);

        var largeSaved = await large.Host.SaveGraphHostChangesAsync(large.Host.SaveChangesAsync, cancellationToken);
        var largeWork = large
            .Probe
            .Capture()
            .Since(largeBefore);

        var smallReport = await Scope(small.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var largeReport = await Scope(large.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, smallSaved);
        Assert.Equal(1, largeSaved);
        Assert.True(smallWork.Starts > 0);

        // WHY: Native command counts are deterministic algorithmic work, independent of CPU
        // speed, machine contention or database latency. No elapsed/memory threshold is asserted.
        Assert.Equal(smallWork.Starts, largeWork.Starts);
        Assert.True(smallReport.IsValid);
        Assert.True(largeReport.IsValid);
        Assert.Same(small.Transaction, small.Host.Database.CurrentTransaction);
        Assert.Same(large.Transaction, large.Host.Database.CurrentTransaction);
    }

    /// <summary>Unrelated corruption remains diagnosable without hidden repair or a full audit.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_LocalIsolatedNodeDeletion_DoesNotRepairUnrelatedMissingArc(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "isolated-node-delete", 8, cancellationToken);
        var removed = await state.Host.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"IncrementalAdjacencyMultiArc\"",
            cancellationToken);

        // Act
        var saved = await state.Host.SaveGraphHostChangesAsync(state.Host.SaveChangesAsync, cancellationToken);
        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var isolatedPresent = await state
            .Host
            .Set<Node>()
            .AsNoTracking()
            .AnyAsync(row => row.Id == 8, cancellationToken);

        // Assert
        Assert.Equal(1, removed);
        Assert.Equal(1, saved);
        Assert.False(isolatedPresent);
        Assert.False(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }

    /// <summary>A corrupt affected original is rejected before the Host receives persistence control.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_LocalOriginal_ChangeRejectsItsMissingBeforeArcBeforeHostCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "edge-update", 8, cancellationToken);
        var removed = await state.Host.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"IncrementalAdjacencyMultiArc\"",
            cancellationToken);

        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => state.Host.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                callbacks++;

                // WHY: SaveGraphHostChangesAsync awaits this save callback before the captured Host scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                return await state.Host.SaveChangesAsync(callbackCancellationToken);
            },
            cancellationToken));

        state.Host.ChangeTracker.Clear();
        var stored = await state
            .Host
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, removed);
        Assert.Equal(0, callbacks);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("edge", stored.Label);
        Assert.False(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }
}
