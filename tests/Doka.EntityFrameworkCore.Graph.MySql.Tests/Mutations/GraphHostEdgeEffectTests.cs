namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies requested original-edge changes made by the selected actual Host-save child.</summary>
public sealed class GraphHostEdgeEffectTests
{
    private static readonly GraphData<string?> s_payload = new("host.direct.payload");
    private static readonly GraphData<bool> s_enabled = new("host.direct.enabled");
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _testOutput;

    public GraphHostEdgeEffectTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper testOutput
    )
    {
        _fixture = fixture;
        _testOutput = testOutput;
    }

    /// <summary>Gets both retained-storage and no-index native profiles.</summary>
    public static TheoryData<string, bool> Layouts => GraphNodeLifecycleTests.Layouts;

    /// <summary>Gets exact no-op, mapped payload and unselected Host-business changes.</summary>
    public static TheoryData<string, bool, int> DataCases
    {
        get
        {
            var result = new TheoryData<string, bool, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                for (var layout = 0; layout < 2; layout++)
                {
                    for (var mode = 0; mode < 3; mode++)
                    {
                        result.Add(target.Alias, layout != 0, mode);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Publishes an edge actually inserted in the same save that establishes its new Host node.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task SameSaveNodeAndEdgeCreationPublishOneActualAddedOriginal(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        var receipt = await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                host.Add(
                                    new NativeEdge
                                    {
                                        GraphId = 7,
                                        FromId = 4,
                                        ToId = 1,
                                        Enabled = true,
                                        Payload = "created",
                                    });

                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.FromId,
                row.ToId,
                row.Payload,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        var added = Assert.Single(output);
        Assert.Equal(GraphDirectEdgeChangeKind.Added, added.Kind);
        Assert.Equal(0, added.OperationIndex);
        Assert.Equal(4, added.Edge.Source);
        Assert.Equal(1, added.Edge.Target);
        Assert.Equal(4, actual.FromId);
        Assert.Equal(1, actual.ToId);
        Assert.Equal("created", actual.Payload);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Publishes mapped native data changes while suppressing no-ops and unrelated business fields.</summary>
    [Theory]
    [MemberData(nameof(DataCases))]
    public async Task HostDataClassificationPreservesNoopsAndUnselectedBusinessChanges(
        string target,
        bool adjacency,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        var receipt = await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                if (mode == 1)
                                {
                                    row.Payload = "after";
                                }
                                else if (mode == 2)
                                {
                                    row.TenantId = 99;
                                }
                                else
                                {
                                    host
                                        .Entry(row)
                                        .Property(edge => edge.Payload)
                                        .IsModified = true;
                                }

                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.Payload,
                row.TenantId,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(mode == 1, receipt.HasDirectChanges);
        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Equal(
            mode == 1
                ? "after"
                : "before",
            actual.Payload);

        Assert.Equal(
            mode == 2
                ? 99
                : 0,
            actual.TenantId);

        if (mode == 1)
        {
            var changed = Assert.Single(output);
            Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, changed.Kind);
            Assert.Equal(0, changed.OperationIndex);
        }
        else
        {
            Assert.Empty(output);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Returns removed and added structures when Host persistence changes an original endpoint.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task HostStructuralReplacementPreservesPreviousAndCurrentReferences(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                row.ToId = 3;
                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => row.ToId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(2, output.Count);
        Assert.Equal(
            2,
            Assert.Single(output, effect => effect.Kind is GraphDirectEdgeChangeKind.Removed)
                .Edge.Target);

        Assert.Equal(
            3,
            Assert.Single(output, effect => effect.Kind is GraphDirectEdgeChangeKind.Added)
                .Edge.Target);

        Assert.All(output, effect => Assert.Equal(0, effect.OperationIndex));
        Assert.Equal(3, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Restores actual Host nodes and originals when the requested direct-result callback fails.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task HostSavedEdgeAndNodeRollBackAfterDirectResultCallbackFailure(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var expected = new InvalidOperationException("Injected Host direct-result callback failure.");
        var observed = 0L;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeEdge
                                    {
                                        GraphId = 7,
                                        FromId = 4,
                                        ToId = 1,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>

                                        // ReSharper disable once AccessToDisposedClosure
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) =>
                {
                    observed = await DirectEdges(effects)
                        .LongCountAsync(signalCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var node = await host
            .Set<NativeNode>()
            .AnyAsync(row => row.Id == 4, cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, observed);
        Assert.False(node);
        Assert.Equal(0, edges);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Compares actual native data when the Host converter collapses before and after model values.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task LossyHostDataConverterDoesNotHideAnActualMappedNativeChange(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, adjacency);
                model
                    .Entity<NativeEdge>()
                    .Property(row => row.Payload)
                    .HasConversion(
                        new ValueConverter<string?, string?>(
                            value => value == null
                                ? null
                                : value.ToLowerInvariant(),
                            value => value == null
                                ? null
                                : value.ToLowerInvariant()))
                    .UseCollation("utf8mb4_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = 'UPPER'", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                host
                                    .Entry(row)
                                    .Property(edge => edge.Payload)
                                    .IsModified = true;

                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(
            GraphDirectEdgeChangeKind.DataChanged,
            Assert.Single(output)
                .Kind);

        Assert.Equal("upper", actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves raw integral Boolean data before a Host save normalizes its physical value.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RawBooleanDataChangeIsNotHiddenByHostModelNormalization(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency, mapEnabled: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Enabled` = 2", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        using var observation = database.Probe.Observe();

        // Act
        try
        {
            await graph
                .Mutations()
                .WithDirectChanges()
                .ExecuteAsync(
                    async (writer, signalCancellationToken) =>
                    {
                        await writer
                            .Node(1L)
                            .AddUsingHostAsync(
                                async saveCancellationToken =>
                                {
                                    var row = await host
                                        .Set<NativeEdge>()
                                        .SingleAsync(saveCancellationToken);

                                    host
                                        .Entry(row)
                                        .Property(edge => edge.Enabled)
                                        .IsModified = true;

                                    await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                            host.SaveChangesAsync(nativeCancellationToken),
                                        saveCancellationToken);
                                },
                                signalCancellationToken);
                    },
                    async (effects, signalCancellationToken) => changes = await DirectEdges(effects)
                        .ToListAsync(signalCancellationToken),
                    cancellationToken);
        }
        catch (GraphQueryException failure) when (failure.Message.Contains(
            "qualified native wire carrier",
            StringComparison.Ordinal))
        {
            foreach (var command in database.Probe.Commands.Where(command => command.Sql.Contains(
                "D0",
                StringComparison.Ordinal)))
            {
                _testOutput.WriteLine(command.Sql);
            }

            throw;
        }

        var actual = await host
            .Database
            .SqlQueryRaw<long>(
                "SELECT CAST(`Enabled` AS SIGNED) AS `Value` FROM `NativeEdges`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(changes);
        Assert.Equal(
            GraphDirectEdgeChangeKind.DataChanged,
            Assert.Single(changes)
                .Kind);

        Assert.Equal(1, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Adds raw mapped-data projections only for explicitly requested native direct results.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task OrdinaryHostSaveDoesNotProjectRequestedOnlyRawDataCarriers(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        await graph
            .Mutations()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                row.Payload = "ordinary";
                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                cancellationToken);

        var ordinary = database.Probe.Commands.Count(command => Regex.IsMatch(command.Sql, @"\bAS `D[0-9]+`"));
        await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                row.Payload = "captured";
                                await host.SaveGraphHostChangesAsync(nativeCancellationToken =>
                                        host.SaveChangesAsync(nativeCancellationToken),
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                (effects, signalCancellationToken) => DirectEdges(effects)
                    .LongCountAsync(signalCancellationToken),
                cancellationToken);

        var requested = database.Probe.Commands.Count(command => Regex.IsMatch(command.Sql, @"\bAS `D[0-9]+`"));

        // Assert
        Assert.Equal(0, ordinary);
        Assert.True(requested > 0);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static GraphEffectSet<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>> DirectEdges(
        GraphMutationEffects<long, long, SimpleEdgeKey<long>> effects
    ) => effects.DirectEdges ?? throw new InvalidOperationException("The requested direct effect set is missing.");

    private static async Task SeedEdgeAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = 'before'", cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        bool adjacency,
        bool mapEnabled = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeNode>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeNode>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeEdge>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model.HasGraph<HostEffectGraph>(graph =>
        {
            graph
                .HasIdentity("host.edge.direct.events")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .HasData(s_payload, data => data.Value(row => row.Payload));

                if (mapEnabled)
                {
                    edge.HasData(s_enabled, data => data.Value(row => row.Enabled));
                }
            });

            if (adjacency)
            {
                graph.Adjacency(storage => storage
                    .ToTables("DirectHost_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            }
        });
    }

    /// <summary>Defines direct effects over actual Host lifecycle callbacks.</summary>
    public sealed class HostEffectGraph : GraphAccess<long, long>;
}
