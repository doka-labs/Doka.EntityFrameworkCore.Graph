namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Separates native, compact-node and compact-original costs without a narrow Host locator.</summary>
    public static TheoryData<string, string, int> WidePhysicalLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var target = 0; target < targets.Count; target++)
            {
                foreach (var layout in s_layouts)
                {
                    cases.Add(targets[target].Alias, layout, 16);
                    cases.Add(targets[target].Alias, layout, 48);
                }
            }

            return cases;
        }
    }

    /// <summary>Measures actual broad physical identities, retained generations and both coordinated writers.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(WidePhysicalLayouts))]
    public async Task MeasureAsync_WidePhysicalNodeAndOriginalKeys_UseTheRequestedProductiveLayout(
        string target,
        string layout,
        int nodes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stages = new List<NativeOperationMeasurement>();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, nodes, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100_000 });

        var descriptor = GraphModelMapping.Get(context.Model, typeof(WidePhysicalGraph));
        var first = WideNodeKey(1);
        var last = WideNodeKey(nodes);
        var shortcutKey = WideOriginalKey(nodes + 1);
        using var observation = database.Probe.Observe();

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var cold = await MeasureAsync(
            "cold-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddNamedEdgeAsync(
                    shortcutKey,
                    new EdgeInput<NativeCode>(first, last),
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var local = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(shortcutKey)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new WidePhysicalOriginal
        {
            GraphId = 7,
            Id = shortcutKey,
            From = first,
            To = last,
        };

        context.Add(hostEdge);
        var hostAdded = await MeasureAsync(
            "host-insert",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var host = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.Remove(hostEdge);
        var hostRemoved = await MeasureAsync(
            "host-delete",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var final = await MeasureAsync(
            "final-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadWideAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var arc = descriptor.Adjacency?.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiArc);
        var plan = await ExplainCandidateAsync(
            context,
            commands,
            cancellationToken,
            "WidePhysicalOriginals",
            arc?.TableName);

        await transaction.CommitAsync(cancellationToken);
        var originalCount = await context
            .Set<WidePhysicalOriginal>()
            .LongCountAsync(cancellationToken);

        _output.WriteLine(
            "WIDE_IDENTITY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Nodes = nodes,
                    OriginalEdges = nodes - 1,
                    PhysicalNodeKey = "GraphId + full converted Unicode Id; no numeric node locator",
                    PhysicalOriginalKey = "GraphId + full converted Unicode Id; no numeric original locator",
                    KeyCharacters = first.Value.Length,
                    KeyUtf8Bytes = Encoding.UTF8.GetByteCount(first.Value),
                    Seed = "wide-physical-chain-v1",
                    SchemaCommands = database.SchemaCommands.Count,
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    ReadView = "one Host RepeatableRead transaction; explicit Host commit",
                    MeasurementBoundary = "diagnostic only; no hardware or load dependent pass/fail thresholds",
                }));

        // Assert
        Assert.True(cold.Reachable);
        Assert.False(cold.ReverseReachable);
        Assert.Equal(
            Enumerable
                .Range(1, nodes - 1)
                .Select(index => WideOriginalKey(index)
                    .Value),
            cold.Originals);

        Assert.Equal(cold.Originals, warm.Originals);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal([shortcutKey.Value], local.Originals);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(local.Originals, host.Originals);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold.Originals, final.Originals);
        Assert.Equal(nodes - 1, originalCount);
        Assert.Equal(
            layout is "nodes" or "both",
            descriptor.Adjacency?.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactNode) is true);

        Assert.Equal(
            layout is "originals" or "both",
            descriptor.Adjacency?.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactOriginal) is true);

        Assert.Equal(
            layout is not "direct",
            arc is not null
            && commands.Any(command =>
                command.Kind == "reader" && command.Sql.Contains(arc.TableName, StringComparison.Ordinal)));

        Assert.NotNull(plan?.Plan);
        Assert.All(indexes, index => Assert.Null(index.PrefixLength));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(
            stages.Where(stage => stage.Name.Contains("read", StringComparison.Ordinal)),
            stage =>
            {
                Assert.Equal(0, stage.HostConstructions);
                Assert.Equal(0, stage.HostMaterializations);
            });
    }

    /// <summary>Checks removal/reintroduction and independent multiedge identities in every physical layout.</summary>
    [Theory]
    [MemberData(nameof(LockCases))]
    public async Task AddNodeAsync_WideIdentityLifecycle_KeepsParallelOriginalsAndRollsBackAllDerivedChanges(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, 2, cancellationToken);

        if (layout is not "direct")
        {
            await using var initialize = await context.Database.BeginTransactionAsync(cancellationToken);
            await context
                .Graph<WidePhysicalGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);

            await initialize.CommitAsync(cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var writer = graph.Mutations();
        var isolated = WideNodeKey(3);
        var parallelKey = WideOriginalKey(2);

        // Act
        var nodeAdded = await writer.AddNodeAsync(isolated, cancellationToken);
        var nodeRemoved = await writer
            .Node(isolated)
            .RemoveAsync(cancellationToken);

        var nodeReintroduced = await writer.AddNodeAsync(isolated, cancellationToken);
        var parallel = await writer.AddNamedEdgeAsync(
            parallelKey,
            new EdgeInput<NativeCode>(WideNodeKey(1), WideNodeKey(2)),
            cancellationToken);

        var removed = await writer
            .Edge(WideOriginalKey(1))
            .RemoveAsync(cancellationToken);

        var path = await graph
            .PathsBetween(WideNodeKey(1), WideNodeKey(2))
            .ShortestAsync(cancellationToken);

        var participates = await graph.ContainsNodeAsync(isolated, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);

        await using var after = database.CreateContext();
        await after.Database.OpenConnectionAsync(cancellationToken);
        await using var read = await after.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var afterGraph = after
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var restored = await afterGraph
            .PathsBetween(WideNodeKey(1), WideNodeKey(2))
            .ShortestAsync(cancellationToken);

        var rolledBackNode = await afterGraph.ContainsNodeAsync(isolated, cancellationToken);
        var originals = await after
            .Set<WidePhysicalOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, nodeAdded.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, nodeRemoved.Outcome);
        Assert.Equal(GraphAddOutcome.Added, nodeReintroduced.Outcome);
        Assert.Equal(GraphAddOutcome.Added, parallel.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(
            parallelKey,
            Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(path.Path))
                .Edge.Key);

        Assert.True(participates);
        Assert.False(rolledBackNode);
        Assert.Equal(
            WideOriginalKey(1),
            Assert.Single(originals)
                .Id);

        Assert.Equal(
            WideOriginalKey(1),
            Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(restored.Path))
                .Edge.Key);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Checks native aliases and colliding local identities in independently scoped compact maps.</summary>
    [Theory]
    [MemberData(nameof(LockCases))]
    public async Task CanReachAsync_WideNativeAliases_KeepCollidingLocalNodeAndOriginalKeysInTheirOwnScope(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, 2, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalInstances` (`Id`) VALUES (8)",
            cancellationToken);

        var first = WideNodeKey(1)
            .Value;

        var second = WideNodeKey(2)
            .Value;

        var original = WideOriginalKey(1)
            .Value;

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `WidePhysicalNodes` (`GraphId`,`Id`) VALUES (8,{first}),(8,{second})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `WidePhysicalOriginals` (`GraphId`,`Id`,`From`,`To`) VALUES (8,{original},{second},{first})",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var firstGraph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var secondGraph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(8L);

        if (layout is not "direct")
        {
            await firstGraph.RebuildAsync(cancellationToken);
            await secondGraph.RebuildAsync(cancellationToken);
        }

        var alias = new NativeCode(
            first
                .ToUpperInvariant()
                .Replace("\u00c9", "E", StringComparison.Ordinal));

        // Act
        var firstForward = await firstGraph.CanReachAsync(alias, WideNodeKey(2), cancellationToken);
        var firstReverse = await firstGraph.CanReachAsync(WideNodeKey(2), alias, cancellationToken);
        var secondForward = await secondGraph.CanReachAsync(alias, WideNodeKey(2), cancellationToken);
        var secondReverse = await secondGraph.CanReachAsync(WideNodeKey(2), alias, cancellationToken);
        var removed = await firstGraph
            .Mutations()
            .Edge(WideOriginalKey(1))
            .RemoveAsync(cancellationToken);

        var remaining = await secondGraph
            .PathsBetween(WideNodeKey(2), alias)
            .ShortestAsync(cancellationToken);

        var rows = await context
            .Set<WidePhysicalOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(firstForward);
        Assert.False(firstReverse);
        Assert.False(secondForward);
        Assert.True(secondReverse);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(
            8L,
            Assert.Single(rows)
                .GraphId);

        var step = Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(remaining.Path));
        Assert.Equal(WideOriginalKey(1), step.Edge.Key);
        Assert.Equal(8L, step.Edge.Graph.Key);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<WideReadResult> ReadWideAsync(
        GraphScope<long, NativeCode, NativeCode> graph,
        NativeCode first,
        NativeCode last,
        CancellationToken cancellationToken
    )
    {
        var reachable = await graph.CanReachAsync(first, last, cancellationToken);
        var reverse = await graph.CanReachAsync(last, first, cancellationToken);
        var path = await graph
            .PathsBetween(first, last)
            .ShortestAsync(cancellationToken);

        var originals = new string[path.Path?.Count ?? 0];

        for (var index = 0; index < originals.Length; index++)
        {
            originals[index] = path.Path![index].Edge.Key.Value;
        }

        return new WideReadResult(reachable, reverse, originals);
    }

    private static async Task SeedWideAsync(
        NativeContext context,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalInstances` (`Id`) VALUES (7)",
            cancellationToken);

        for (var index = 1; index <= nodes; index++)
        {
            var key = WideNodeKey(index)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `WidePhysicalNodes` (`GraphId`,`Id`) VALUES (7,{key})",
                cancellationToken);
        }

        for (var index = 1; index < nodes; index++)
        {
            var key = WideOriginalKey(index)
                .Value;

            var from = WideNodeKey(index)
                .Value;

            var to = WideNodeKey(index + 1)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `WidePhysicalOriginals` (`GraphId`,`Id`,`From`,`To`) VALUES (7,{key},{from},{to})",
                cancellationToken);
        }
    }

    private static void ConfigureWide(
        ModelBuilder model,
        string layout
    )
    {
        model
            .Entity<WidePhysicalInstance>()
            .ToTable("WidePhysicalInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WidePhysicalInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<WidePhysicalNode>()
            .ToTable("WidePhysicalNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .ValueGeneratedNever();

        var original = model
            .Entity<WidePhysicalOriginal>()
            .ToTable("WidePhysicalOriginals")
            .UseStorageEngine("InnoDB");

        original.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        original
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .ValueGeneratedNever();

        original
            .Property(row => row.From)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        original
            .Property(row => row.To)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<WidePhysicalGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<WidePhysicalInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<WidePhysicalNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<WidePhysicalOriginal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            if (layout is not "direct")
            {
                graph.Adjacency(adjacency => ConfigureAdjacency(adjacency, layout));
            }
        });
    }

    private static NativeCode WideNodeKey(
        int index
    ) => new(
        "node-r\u00e9sum\u00e9-"
        + new string('x', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture));

    private static NativeCode WideOriginalKey(
        int index
    ) => new(
        "edge-r\u00e9sum\u00e9-"
        + new string('y', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture));

    private sealed record WideReadResult(
        bool Reachable,
        bool ReverseReachable,
        string[] Originals
    );

    /// <summary>Uses broad physical and canonical node/original keys without hidden numeric Host anchors.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WidePhysicalGraph : GraphAccess<long, NativeCode, NativeCode> { }

    /// <summary>Supplies one actual instance independently of its derived storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WidePhysicalInstance
    {
        /// <summary>Gets or sets the Host instance key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies a broad full physical node identity, with no auxiliary numeric locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WidePhysicalNode : INativeHostEntity
    {
        /// <summary>Gets or sets the complete instance coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted native canonical and physical key.</summary>
        public NativeCode Id { get; set; }
    }

    /// <summary>Supplies one independently named original with a broad full physical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WidePhysicalOriginal : INativeHostEntity
    {
        /// <summary>Gets or sets the complete instance coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independently addressable complete original key.</summary>
        public NativeCode Id { get; set; }

        /// <summary>Gets or sets the original source key.</summary>
        public NativeCode From { get; set; }

        /// <summary>Gets or sets the original target key.</summary>
        public NativeCode To { get; set; }
    }
}
