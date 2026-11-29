namespace Doka.Graph.Providers.Tests;

/// <summary>Checks derived-state maintenance and genuine Host saves under the same native transaction.</summary>
public sealed class ProviderHostMaintenanceTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostMaintenanceTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// A preview is observational; an explicit rebuild preserves original data and valid derived state.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ValidateAsync_ValidationPreviewAnd_RebuildRemainSeparateExplicitOperations(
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
            ProviderSeed.Edge(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var maintenance = ProviderSeed
            .Scope(host)
            .Maintenance();

        var before = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Act
        var report =
            await maintenance.ValidateAsync(new GraphValidationOptions { MaximumFindings = 0 }, cancellationToken);

        var plan = await maintenance.PlanRebuildAsync(GraphRebuildMode.WritePaused, cancellationToken);
        var afterPreview = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        await maintenance.RebuildAsync(cancellationToken);
        var rebuilt = await maintenance.ValidateAsync(cancellationToken);
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var afterRebuild = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(report.IsValid);
        Assert.Equal(GraphValidationAreas.AllConfigured, report.ValidatedAreas);
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.NotEmpty(plan.Targets);
        Assert.Equal(6L, plan.NodeCount.Value);
        Assert.Equal(2L, plan.EdgeCount.Value);
        Assert.Equal(before, afterPreview);
        Assert.Equal(before, afterRebuild);
        Assert.True(rebuilt.IsValid);
        Assert.Equal(
            new long[] { 2, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Publishes changed endpoints to adjacency and invalidates versions after an actual Host save.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_ControlledHost_SaveCoordinatesOriginalsAdjacencyAndVersions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var oldVersion = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var original = await host.Edges.SingleAsync(cancellationToken);
        original.Target = 4;

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var currentVersion = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(oldVersion)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), cancellationToken));

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(
            4L,
            Assert.Single(reached)
                .Key);

        Assert.NotEqual(oldVersion.Export(), currentVersion.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects an invalid duration in the genuine Host pipeline and restores persisted graph state.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_FailedHost_SaveCompensatesOriginalAndDerivedChanges(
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

        var original = await host.Edges.SingleAsync(cancellationToken);
        original.Duration = TimeSpan.FromTicks(-1);

        // Act
        var failure =
            await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken));

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var recovered = await ProviderSeed
            .Journey(host)
            .DepartAt(ProviderSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(TimeSpan.FromSeconds(1), stored.Duration);
        Assert.Equal(ProviderSeed.Epoch.AddSeconds(1), recovered.Journey!.ArrivalUtc);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Detects delete/recreate incarnation changes even when the logical key and data are identical.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveAsync_PrivateIncarnations_PreventAbaConditionalWrites(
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

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        // Act
        await writer
            .Edge(11L)
            .RemoveAsync(cancellationToken);

        await writer.AddNamedEdgeAsync(11L, new EdgeInput<long>(1, 4), cancellationToken);
        var after = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var rejected = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(before)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(rejected);
        Assert.Equal(11L, stored.Id);
        Assert.Equal("edge", stored.Label);
        Assert.Empty(host.ChangeTracker.Entries());
    }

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

                    await host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(currentCancellationToken);
                        },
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

                    // ReSharper disable once AccessToDisposedClosure
                    host.SaveChangesAsync,
                    callbackCancellationToken);

                firstChildCompleted = true;
                edge.Duration = TimeSpan.FromTicks(-1);

                // WHY: The awaited mutation group joins this callback and any nested save before disposing the captured
                // Host.
                // ReSharper disable once AccessToDisposedClosure
                await host.SaveGraphHostChangesAsync(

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

    /// <summary>
    /// Advances the actual owning edge proof when the Host adds and deletes an auxiliary availability row.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task Remove_HostAuxiliary_AddDeleteUpdatesOwnerVersionWithoutReplacingTheOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var oldWindow = await host.EdgeWindows.SingleAsync(cancellationToken);
        var replacement = new ProviderEdgeWindow
        {
            EdgeId = 11,
            StartUtc = epoch,
            EndUtc = epoch.AddHours(2),
        };

        // Act
        host.EdgeWindows.Remove(oldWindow);
        host.EdgeWindows.Add(replacement);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var afterAdd = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var inside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(cancellationToken);

        var outside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddHours(3))
            .Edges
            .LongCountAsync(cancellationToken);

        host.EdgeWindows.Remove(await host.EdgeWindows.SingleAsync(cancellationToken));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var afterDelete = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var unavailable = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), afterAdd.Export());
        Assert.NotEqual(afterAdd.Export(), afterDelete.Export());
        Assert.Equal(1L, inside);
        Assert.Equal(0L, outside);
        Assert.Equal(0L, unavailable);
        Assert.Equal(11L, stored.Id);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(4L, stored.Target);
        Assert.Equal("edge-11", stored.Label);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    // WHY: Assert.Equal compares the expected and actual effects by record value equality.
    // ReSharper disable NotAccessedPositionalProperty.Local
    private sealed record HostDirectEffect(
        long Operation,
        GraphDirectEdgeChangeKind Kind,
        long Key
    );

    // ReSharper restore NotAccessedPositionalProperty.Local
}
