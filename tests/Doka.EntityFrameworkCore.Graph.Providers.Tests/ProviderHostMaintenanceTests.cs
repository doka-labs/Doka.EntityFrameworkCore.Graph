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
    public async Task ValidationPreviewAndRebuildRemainSeparateExplicitOperations(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var maintenance = ProviderSeed
            .Scope(host)
            .Maintenance();

        var before = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(token);

        // Act
        var report = await maintenance.ValidateAsync(new GraphValidationOptions { MaximumFindings = 0 }, token);
        var plan = await maintenance.PlanRebuildAsync(GraphRebuildMode.WritePaused, token);
        var afterPreview = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(token);

        await maintenance.RebuildAsync(token);
        var rebuilt = await maintenance.ValidateAsync(token);
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(token);

        var afterRebuild = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(token);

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
    public async Task ControlledHostSaveCoordinatesOriginalsAdjacencyAndVersions(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var oldVersion = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var original = await host.Edges.SingleAsync(token);
        original.Target = 4;

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(token);

        var currentVersion = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(oldVersion)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), token));

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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
    public async Task FailedHostSaveCompensatesOriginalAndDerivedChanges(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var original = await host.Edges.SingleAsync(token);
        original.Duration = TimeSpan.FromTicks(-1);

        // Act
        var failure = await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token));
        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(token);

        var recovered = await ProviderSeed
            .Journey(host)
            .DepartAt(ProviderSeed.Epoch)
            .EarliestArrivalAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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
    public async Task PrivateIncarnationsPreventABAConditionalWrites(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        // Act
        await writer
            .Edge(11L)
            .RemoveAsync(token);

        await writer.AddNamedEdgeAsync(11L, new EdgeInput<long>(1, 4), token);
        var after = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var rejected = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(before)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), token));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(token);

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
    public async Task GroupReceiptCountsDirectHostSavesAndExposesNativeAddDataRemoveEffects(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        List<HostDirectEffect> direct = [];
        var callbacks = 0;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, cancellation) =>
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
                        async current =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(current);
                        },
                        cancellation);

                    host.ChangeTracker.Clear();
                    var changed = await host.Edges.SingleAsync(row => row.Id == 11, cancellation);
                    changed.Label = "changed-by-host";
                    await host.SaveGraphHostChangesAsync(
                        async current =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(current);
                        },
                        cancellation);

                    host.ChangeTracker.Clear();
                    host.EdgeWindows.RemoveRange(
                        await host
                            .EdgeWindows
                            .Where(row => row.EdgeId == 12)
                            .ToListAsync(cancellation));

                    host.Sections.RemoveRange(
                        await host
                            .Sections
                            .Where(row => row.EdgeId == 12)
                            .ToListAsync(cancellation));

                    host.Edges.Remove(await host.Edges.SingleAsync(row => row.Id == 12, cancellation));
                    await host.SaveGraphHostChangesAsync(
                        async current =>
                        {
                            callbacks++;

                            return await host.SaveChangesAsync(current);
                        },
                        cancellation);
                },
                async (effects, cancellation) =>
                {
                    direct = await effects.DirectEdges!
                        .Select(change => new HostDirectEffect(
                            change.OperationIndex,
                            change.Kind,
                            change.Edge.Key))
                        .ToListAsync(cancellation);

                    direct.Sort(static (left, right) => left.Operation.CompareTo(right.Operation));
                },
                token);

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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
    public async Task GroupReceiptDoesNotCountLifecycleContainedHostSavesAsExtraChildren(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var callbacks = 0;
        long directEdges = -1;
        var writer = ProviderSeed.Writer(host);

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group
                        .Node(7)
                        .AddUsingHostAsync(
                            async current =>
                            {
                                host.Nodes.Add(
                                    new ProviderNode
                                    {
                                        Id = 7,
                                        Name = "lifecycle-node",
                                    });

                                host.NodeWindows.Add(new ProviderNodeWindow { NodeId = 7 });
                                await host.SaveGraphHostChangesAsync(
                                    async saveToken =>
                                    {
                                        callbacks++;

                                        return await host.SaveChangesAsync(saveToken);
                                    },
                                    current);
                            },
                            cancellation);

                    host.ChangeTracker.Clear();
                    await group
                        .Node(7)
                        .RemoveUsingHostAsync(
                            async current =>
                            {
                                host.NodeWindows.RemoveRange(
                                    await host
                                        .NodeWindows
                                        .Where(row => row.NodeId == 7)
                                        .ToListAsync(current));

                                host.Nodes.Remove(await host.Nodes.SingleAsync(row => row.Id == 7, current));
                                await host.SaveGraphHostChangesAsync(
                                    async saveToken =>
                                    {
                                        callbacks++;

                                        return await host.SaveChangesAsync(saveToken);
                                    },
                                    current);
                            },
                            cancellation);
                },
                async (effects, cancellation) =>
                {
                    directEdges = await effects.DirectEdges!.LongCountAsync(cancellation);
                },
                token);

        host.ChangeTracker.Clear();
        var nodes = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(token);

        var windows = await host
            .NodeWindows
            .AsNoTracking()
            .LongCountAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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
    public async Task FailedHostGroupRestoresPriorChildVersionsAndKeepsOuterHostWork(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Correlation, "outer-prefix"),
                token);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var firstChildCompleted = false;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (_, cancellation) =>
            {
                var edge = await host.Edges.SingleAsync(row => row.Id == 11, cancellation);
                edge.Label = "provisional-host-label";
                await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellation);
                firstChildCompleted = true;
                edge.Duration = TimeSpan.FromTicks(-1);
                await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellation);
            },
            token));

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(token);

        var after = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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
    public async Task HostAuxiliaryAddDeleteUpdatesOwnerVersionWithoutReplacingTheOriginal(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var oldWindow = await host.EdgeWindows.SingleAsync(token);
        var replacement = new ProviderEdgeWindow
        {
            EdgeId = 11,
            StartUtc = epoch,
            EndUtc = epoch.AddHours(2),
        };

        // Act
        host.EdgeWindows.Remove(oldWindow);
        host.EdgeWindows.Add(replacement);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var afterAdd = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var inside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(token);

        var outside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddHours(3))
            .Edges
            .LongCountAsync(token);

        host.EdgeWindows.Remove(await host.EdgeWindows.SingleAsync(token));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var afterDelete = await writer
            .Edge(11)
            .ReadVersionAsync(token);

        var unavailable = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(token);

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(token);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(token);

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

    private sealed record HostDirectEffect(
        long Operation,
        GraphDirectEdgeChangeKind Kind,
        long Key
    );
}
