namespace Doka.Graph.Testing;

/// <summary>
/// Compares reachability deltas with cyclic self pairs against the difference of the cyclic connection relation before
/// and after one mutation group.
/// </summary>
internal static class GraphCyclicSelfPairDeltaScenario
{
    internal const long Instance = 1;

    /// <summary>Maps six nodes in one instance, with self edges, and optionally a maintained adjacency.</summary>
    internal static void Configure(
        ModelBuilder model,
        bool adjacency,
        bool globalKeys = false
    )
    {
        var instance = model
            .Entity<GraphScaleInstance>()
            .ToTable("CyclicInstances");

        instance.HasKey(row => row.Id);
        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<GraphScaleNode>()
            .ToTable("CyclicNodes");

        if (globalKeys)
        {
            node.HasKey(row => row.Id);
        }
        else
        {
            node.HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });
        }

        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edge = model
            .Entity<GraphScaleEdge>()
            .ToTable("CyclicEdges");

        if (globalKeys)
        {
            edge.HasKey(row => row.Id);
        }
        else
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });
        }

        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edge
            .Property(row => row.Payload)
            .HasMaxLength(80)
            .HasDefaultValue("seed");

        model.HasGraph<GraphCyclicDeltaAccess>(graph =>
        {
            graph
                .HasIdentity("testing.cyclic-delta")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<GraphScaleInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<GraphScaleNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<GraphScaleEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("CyclicAdj"));
            }
        });
    }

    /// <summary>Seeds the instance, nodes 1 to 6 and the given edges inside the caller's transaction.</summary>
    internal static async Task PrepareAsync(
        DbContext host,
        bool adjacency,
        CancellationToken cancellationToken,
        params (long Id, long Source, long Target)[] edges
    )
    {
        host.Add(new GraphScaleInstance { Id = Instance });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        if (adjacency)
        {
            await Graph(host, reconstruct: false)
                .Maintenance()
                .RebuildAsync(cancellationToken);
        }

        host.AddRange(
            Enumerable
                .Range(1, 6)
                .Select(id => new GraphScaleNode
                {
                    GraphId = Instance,
                    Id = id,
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        var writer = Graph(host, reconstruct: false)
            .Mutations();

        foreach (var (id, source, target) in edges)
        {
            await writer.AddNamedEdgeAsync(id, new EdgeInput<long>(source, target), cancellationToken);
        }
    }

    /// <summary>Captures cyclic and direct changes and both reference relations for one group.</summary>
    internal static async Task<GraphCyclicDeltaObservation> CaptureAsync(
        DbContext host,
        bool? reconstruct,
        Func<GraphMutationWriter<long, long, long>, CancellationToken, Task> work,
        CancellationToken cancellationToken,
        Func<GraphReachabilityDeltaRequest<long, long>, GraphReachabilityDeltaRequest<long, long>>? select = null
    )
    {
        // WHY: Null exercises the public default without opting into either internal comparison strategy.
        var graph = reconstruct is { } strategy
            ? Graph(host, strategy)
            : host
                .Graph<GraphCyclicDeltaAccess>()
                .InGraph(Instance)
                .Structural();

        var before = await ReferenceAsync(graph, cancellationToken);
        var writer = graph.Mutations();
        var delta = writer
            .ReachabilityDelta()
            .IncludingCyclicSelfPairs();

        if (select is not null)
        {
            delta = select(delta);
        }

        List<GraphReachabilityChange<long, long>> added = [];
        List<GraphReachabilityChange<long, long>> removed = [];
        List<GraphDirectEdgeChange<long, long, long>> direct = [];

        await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                work,
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.ToListAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.ToListAsync(callbackCancellationToken);
                    direct = await effects.DirectEdges!.ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var after = await ReferenceAsync(graph, cancellationToken);

        return new GraphCyclicDeltaObservation(
            Shape(added),
            Shape(removed),
            direct
                .Select(change => (change.Kind, change.Edge.Key, change.Edge.Source, change.Edge.Target))
                .Order()
                .ToArray(),
            before,
            after);
    }

    /// <summary>Requires the reported delta to equal the difference of the cyclic connection relation.</summary>
    internal static void AssertMatchesReference(
        GraphCyclicDeltaObservation observation
    )
    {
        Assert.Equal(
            observation
                .After
                .Except(observation.Before)
                .Order(),
            observation.Added);

        Assert.Equal(
            observation
                .Before
                .Except(observation.After)
                .Order(),
            observation.Removed);
    }

    /// <summary>Gets the delta request of a fresh writer for combination checks without a mutation.</summary>
    internal static GraphReachabilityDeltaRequest<long, long> Request(
        DbContext host
    ) => Graph(host, reconstruct: false)
        .Mutations()
        .ReachabilityDelta();

    private static GraphScope<long, long, long> Graph(
        DbContext host,
        bool reconstruct
    ) => host
        .Graph<GraphCyclicDeltaAccess>()
        .InGraph(Instance)
        .Structural()
        .WithQueryOptions(
            new GraphQueryOptions
            {
                Algorithms = new GraphAlgorithmOptions
                {
                    MutationComparison = new GraphMutationComparisonOptions
                    {
                        DeltaCapture = reconstruct
                            ? GraphDeltaCaptureStrategy.ReconstructOldView
                            : GraphDeltaCaptureStrategy.InitialPairs,
                    },
                },
            });

    private static async Task<(long Source, long Target)[]> ReferenceAsync(
        GraphScope<long, long, long> graph,
        CancellationToken cancellationToken
    ) => Shape(
        await graph
            .ConnectionsTo(_ => true)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken));

    private static (long Source, long Target)[] Shape(
        IEnumerable<GraphReachabilityChange<long, long>> pairs
    ) => pairs
        .Select(pair => (pair.Source.Key, pair.Target.Key))
        .Order()
        .ToArray();

    private static (long Source, long Target)[] Shape(
        IEnumerable<GraphConnectionPair<long, long>> pairs
    ) => pairs
        .Select(pair => (pair.Source.Key, pair.Target.Key))
        .Order()
        .ToArray();
}
