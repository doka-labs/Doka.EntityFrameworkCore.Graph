namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    /// <summary>Counts direct Host-save children once and publishes their actual original-edge effects.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_GroupReceiptCountsDirectHost_SavesAndExposesNativeAddDataRemoveEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        List<HostDirectEffect> direct = [];
        var callbacks = 0;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    host.Edges.Add(ProviderSeed.Edge(21, 3, 4));
                    host.EdgeWindows.Add(new ProviderEdgeWindow { EdgeId = 21 });
                    host.Sections.Add(
                        new ProviderDurationSection
                        {
                            EdgeId = 21,
                            Kind = GraphDurationSectionKind.Constant,
                            BaseDuration = TimeSpan.FromSeconds(1),
                            OriginUtc = ProviderSeed.Epoch,
                        });

                    await ProviderExplicitKeys.SaveAsync<ProviderEdge>(
                        host,
                        () => host.SaveGraphHostChangesAsync(
                            async currentCancellationToken =>
                            {
                                callbacks++;

                                return await host.SaveChangesAsync(currentCancellationToken);
                            },
                            callbackCancellationToken),
                        callbackCancellationToken);

                    host.ChangeTracker.Clear();
                    var changed = await host.Edges.SingleAsync(row => row.Id == 11, callbackCancellationToken);
                    changed.Label = "changed-by-host";
                    await host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);

                    host.ChangeTracker.Clear();
                    host.EdgeWindows.RemoveRange(
                        await host
                            .EdgeWindows
                            .Where(row => row.EdgeId == 12)
                            .ToListAsync(callbackCancellationToken));

                    host.Sections.RemoveRange(
                        await host
                            .Sections
                            .Where(row => row.EdgeId == 12)
                            .ToListAsync(callbackCancellationToken));

                    host.Edges.Remove(await host.Edges.SingleAsync(row => row.Id == 12, callbackCancellationToken));
                    await host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    direct = await effects.DirectEdges!
                        .Select(change => new HostDirectEffect(
                            change.OperationIndex,
                            change.Kind,
                            change.Edge.Key))
                        .ToListAsync(callbackCancellationToken);

                    direct.Sort(static (left, right) => left.Operation.CompareTo(right.Operation));
                },
                cancellationToken);

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(3, callbacks);
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(
            new HostDirectEffect[]
            {
                new(0, GraphDirectEdgeChangeKind.Added, 21),
                new(1, GraphDirectEdgeChangeKind.DataChanged, 11),
                new(2, GraphDirectEdgeChangeKind.Removed, 12),
            },
            direct);

        Assert.Equal(new long[] { 11, 13, 21 }, stored.Select(row => row.Id));
        Assert.Equal(
            "changed-by-host",
            Assert.Single(stored, row => row.Id == 11)
                .Label);

        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Counts the lifecycle operation once when its explicit Host callback performs the actual save.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_GroupReceipt_DoesNotCountLifecycleContainedHostSavesAsExtraChildren(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var callbacks = 0;
        long directEdges = -1;
        var writer = ProviderSeed.Writer(host);

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Node(7)
                        .AddUsingHostAsync(
                            async currentCancellationToken =>
                            {
                                host.Nodes.Add(
                                    new ProviderNode
                                    {
                                        Id = 7,
                                        Name = "lifecycle-node",
                                    });

                                host.NodeWindows.Add(new ProviderNodeWindow { NodeId = 7 });
                                await host.SaveGraphHostChangesAsync(
                                    async saveCancellationToken =>
                                    {
                                        callbacks++;

                                        return await host.SaveChangesAsync(saveCancellationToken);
                                    },
                                    currentCancellationToken);
                            },
                            callbackCancellationToken);

                    host.ChangeTracker.Clear();
                    await group
                        .Node(7)
                        .RemoveUsingHostAsync(
                            async currentCancellationToken =>
                            {
                                host.NodeWindows.RemoveRange(
                                    await host
                                        .NodeWindows
                                        .Where(row => row.NodeId == 7)
                                        .ToListAsync(currentCancellationToken));

                                host.Nodes.Remove(
                                    await host.Nodes.SingleAsync(
                                        row => row.Id == 7,
                                        currentCancellationToken));

                                await host.SaveGraphHostChangesAsync(
                                    async saveCancellationToken =>
                                    {
                                        callbacks++;

                                        return await host.SaveChangesAsync(saveCancellationToken);
                                    },
                                    currentCancellationToken);
                            },
                            callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    directEdges = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken);

        host.ChangeTracker.Clear();
        var nodes = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        var windows = await host
            .NodeWindows
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(2, callbacks);
        Assert.Equal(2L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(0L, directEdges);
        Assert.Equal(6L, nodes);
        Assert.Equal(6L, windows);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Rolls back an earlier successful Host-save child when a later Host child violates graph rules.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_FailedHostGroup_RestoresPriorChildVersionsAndKeepsOuterHostWork(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Correlation, "outer-prefix"),
                cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var firstChildCompleted = false;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (_, callbackCancellationToken) =>
            {
                // WHY: The awaited mutation group joins this callback and any nested save before disposing the captured
                // Host.
                // ReSharper disable once AccessToDisposedClosure
                var edge = await host.Edges.SingleAsync(row => row.Id == 11, callbackCancellationToken);
                edge.Label = "provisional-host-label";

                // WHY: The awaited mutation group joins this callback and any nested save before disposing the captured
                // Host.
                // ReSharper disable once AccessToDisposedClosure
                await host.SaveGraphHostChangesAsync(

                    // WHY: The awaited mutation group runs this save callback before the captured Host is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.SaveChangesAsync,
                    callbackCancellationToken);

                firstChildCompleted = true;
                edge.Duration = TimeSpan.FromTicks(-1);

                // WHY: The awaited mutation group joins this callback and any nested save before disposing the captured
                // Host.
                // ReSharper disable once AccessToDisposedClosure
                await host.SaveGraphHostChangesAsync(

                    // WHY: The awaited mutation group runs this save callback before the captured Host is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.SaveChangesAsync,
                    callbackCancellationToken);
            },
            cancellationToken));

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var after = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.True(firstChildCompleted);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("edge-11", stored.Label);
        Assert.Equal(TimeSpan.FromSeconds(1), stored.Duration);
        Assert.Equal(before.Export(), after.Export());
        Assert.Equal("outer-prefix", prefix);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
