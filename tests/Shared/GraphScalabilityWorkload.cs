namespace Doka.Graph.Testing;

/// <summary>Owns one native large graph and the same public foreground workload for both adapter families.</summary>
internal static class GraphScalabilityWorkload
{
    internal const long Instance = 1;

    /// <summary>Uses narrow Host identities and an explicit instance anchor without private fixture rows.</summary>
    internal static void Configure(
        ModelBuilder model,
        bool adjacency
    )
    {
        var instance = model
            .Entity<GraphScaleInstance>()
            .ToTable("ScaleInstances");

        instance.HasKey(row => row.Id);
        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<GraphScaleNode>()
            .ToTable("ScaleNodes");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edge = model
            .Entity<GraphScaleEdge>()
            .ToTable("ScaleEdges");

        edge.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edge
            .Property(row => row.Payload)
            .HasMaxLength(80)
            .HasDefaultValue("seed");

        model.HasGraph<GraphScalabilityAccess>(graph =>
        {
            graph
                .HasIdentity("scalability.public")
                .IsDirected()
                .IsMultigraph();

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
                graph.Adjacency(storage => storage.ToTables("ScaleAdj"));
            }
        });
    }

    /// <summary>Seeds only authoritative Host tables using bounded server-side numeric generation.</summary>
    internal static async Task SeedAsync(
        DbContext host,
        int edges,
        bool postgres,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var nodes = sql.DelimitIdentifier("ScaleNodes");
        var originals = sql.DelimitIdentifier("ScaleEdges");
        var id = sql.DelimitIdentifier("Id");
        var graph = sql.DelimitIdentifier("GraphId");
        var source = sql.DelimitIdentifier("Source");
        var target = sql.DelimitIdentifier("Target");
        var payload = sql.DelimitIdentifier("Payload");
        if (postgres)
        {
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"ScaleInstances\" (\"Id\") VALUES ({Instance})",
                cancellationToken);
        }
        else
        {
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `ScaleInstances` (`Id`) VALUES ({Instance})",
                cancellationToken);
        }

        var numbers = postgres
            ? "SELECT generate_series(1, {0}) AS n"
            : MySqlNumbers();

        var nodeInsert = $$"""
            INSERT INTO {{nodes}} ({{graph}},{{id}})
            SELECT 1,n FROM ({{numbers}}) AS scale_numbers
            WHERE n <= {0}
            """;

        // WHY: All SQL identifiers are fixed fixture names delimited by the executing provider;
        // the population size is a command parameter, not interpolated executable SQL.
        await host.Database.ExecuteSqlRawAsync(nodeInsert, new object[] { edges + 4 }, cancellationToken);
        var edgeInsert = $$"""
            INSERT INTO {{originals}} ({{graph}},{{id}},{{source}},{{target}},{{payload}})
            SELECT 1,n,CASE WHEN n=1 THEN 1 WHEN n=2 THEN 2 ELSE n+3 END,
                CASE WHEN n=1 THEN 2 WHEN n=2 THEN 3 ELSE 5 END,'seed'
            FROM ({{numbers}}) AS scale_numbers
            WHERE n <= {0}
            """;

        await host.Database.ExecuteSqlRawAsync(edgeInsert, new object[] { edges }, cancellationToken);
    }

    /// <summary>Runs public reads, original writers and coordinated persistence in one Host frame.</summary>
    internal static async Task<GraphScaleOutcome> ExecuteAsync(
        DbContext host,
        int edges,
        bool adjacency,
        IsolationLevel isolation,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, long>>>? nativeSnapshot,
        List<GraphScaleStage>? stages,
        CancellationToken cancellationToken,
        Action<GraphScaleStage>? completedStage = null,
        bool commit = true
    )
    {
        await using var transaction = await host.Database.BeginTransactionAsync(isolation, cancellationToken);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(Instance)
            .Structural();

        if (adjacency)
        {
            if (nativeSnapshot is null)
            {
                await graph
                    .Maintenance()
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await ObserveAsync(
                    "initial-public-rebuild",
                    async callbackCancellationToken =>
                    {
                        await graph
                            .Maintenance()
                            .RebuildAsync(callbackCancellationToken);

                        return true;
                    },
                    cancellationToken
                );
            }
        }

        var cold = nativeSnapshot is null
            ? await ReadAsync(graph, cancellationToken)
            : await ObserveAsync(
                "cold-read",
                callbackCancellationToken => ReadAsync(graph, callbackCancellationToken),
                cancellationToken);

        var warm = nativeSnapshot is null
            ? await ReadAsync(graph, cancellationToken)
            : await ObserveAsync(
                "warm-read",
                callbackCancellationToken => ReadAsync(graph, callbackCancellationToken),
                cancellationToken);

        var populatedCount = nativeSnapshot is null
            ? await graph
                .IncomingNeighborsOf(5L)
                .LongCountAsync(cancellationToken)
            : await ObserveAsync(
                "large-native-neighbor-count",
                callbackCancellationToken => graph
                    .IncomingNeighborsOf(5L)
                    .LongCountAsync(callbackCancellationToken),
                cancellationToken
            );

        var populationPage = nativeSnapshot is null
            ? await graph
                .IncomingNeighborsOf(5L)
                .OrderBy(row => row.Key)
                .ToPageAsync(new GraphPageRequest.Offset(0, 50, IncludeCount: true), cancellationToken)
            : await ObserveAsync(
                "large-native-neighbor-page",
                callbackCancellationToken => graph
                    .IncomingNeighborsOf(5L)
                    .OrderBy(row => row.Key)
                    .ToPageAsync(new GraphPageRequest.Offset(0, 50, IncludeCount: true), callbackCancellationToken),
                cancellationToken
            );

        var localKey = (long)edges + 1;
        var localAdd = nativeSnapshot is null
            ? await graph
                .Mutations()
                .AddNamedEdgeAsync(
                    localKey,
                    new EdgeInput<long>(1L, 3L),
                    cancellationToken)
            : await ObserveAsync(
                "local-add",
                callbackCancellationToken => graph
                    .Mutations()
                    .AddNamedEdgeAsync(
                        localKey,
                        new EdgeInput<long>(1L, 3L),
                        callbackCancellationToken),
                cancellationToken
            );

        var localPath = nativeSnapshot is null
            ? await graph
                .PathsBetween(1L, 3L)
                .ShortestAsync(cancellationToken)
            : await ObserveAsync(
                "read-after-local-add",
                callbackCancellationToken => graph
                    .PathsBetween(1L, 3L)
                    .ShortestAsync(callbackCancellationToken),
                cancellationToken
            );

        var localRemove = nativeSnapshot is null
            ? await graph
                .Mutations()
                .Edge(localKey)
                .RemoveAsync(cancellationToken)
            : await ObserveAsync(
                "local-remove",
                callbackCancellationToken => graph
                    .Mutations()
                    .Edge(localKey)
                    .RemoveAsync(callbackCancellationToken),
                cancellationToken
            );

        var hostOriginal = new GraphScaleEdge
        {
            GraphId = Instance,
            Id = edges + 2L,
            Source = 3L,
            Target = 1L,
            Payload = "Host insertion",
        };

        host.Add(hostOriginal);
        var hostAdd = nativeSnapshot is null
            ? await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken)
            : await ObserveAsync(
                "host-add",
                callbackCancellationToken =>
                    host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
                cancellationToken);

        var hostVisible = nativeSnapshot is null
            ? await graph.CanReachAsync(3L, 1L, cancellationToken)
            : await ObserveAsync(
                "read-after-host-add",
                callbackCancellationToken => graph.CanReachAsync(3L, 1L, callbackCancellationToken),
                cancellationToken
            );

        hostOriginal.Target = 2L;
        var hostUpdate = nativeSnapshot is null
            ? await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken)
            : await ObserveAsync(
                "host-endpoint-update",
                callbackCancellationToken =>
                    host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
                cancellationToken);

        var replacementVisible = nativeSnapshot is null
            ? await graph.CanReachAsync(3L, 2L, cancellationToken)
            : await ObserveAsync(
                "read-after-host-update",
                callbackCancellationToken => graph.CanReachAsync(3L, 2L, callbackCancellationToken),
                cancellationToken
            );

        host.Remove(hostOriginal);
        var hostRemove = nativeSnapshot is null
            ? await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken)
            : await ObserveAsync(
                "host-remove",
                callbackCancellationToken =>
                    host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
                cancellationToken);

        host.ChangeTracker.Clear();
        var final = nativeSnapshot is null
            ? await ReadAsync(graph, cancellationToken)
            : await ObserveAsync(
                "final-read",
                callbackCancellationToken => ReadAsync(graph, callbackCancellationToken),
                cancellationToken);

        var authoritativeEdges = await host
            .Set<GraphScaleEdge>()
            .LongCountAsync(cancellationToken);

        var authoritativeNodes = await host
            .Set<GraphScaleNode>()
            .LongCountAsync(cancellationToken);

        if (commit)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            // WHY: BDN repeats an identical authoritative input; rollback also measures owned cleanup.
            await transaction.RollbackAsync(cancellationToken);
        }

        return new GraphScaleOutcome(
            cold,
            warm,
            final,
            populatedCount,
            populationPage.Items.Count,
            populationPage.TotalCount,
            populationPage
                .Items
                .Select(row => row.Key)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            localAdd.Outcome,
            localRemove.Outcome,
            localPath.Path?.Count,
            hostAdd,
            hostUpdate,
            hostRemove,
            hostVisible,
            replacementVisible,
            authoritativeEdges,
            authoritativeNodes);

        async Task<T> ObserveAsync<T>(
            string name,
            Func<CancellationToken, Task<T>> operation,
            CancellationToken localCancellationToken
        )
        {
            // WHY: The benchmark takes the direct-await branches; only structural tests collect stages.
            var snapshot = nativeSnapshot
                ?? throw new InvalidOperationException("Native observation requires a snapshot source.");

            var before = await snapshot(localCancellationToken);
            var value = await operation(localCancellationToken);
            var after = await snapshot(localCancellationToken);
            var delta = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var item in after)
            {
                if (before.TryGetValue(item.Key, out var prior))
                {
                    delta.Add(item.Key, item.Value - prior);
                }
            }

            var stage = new GraphScaleStage(name, delta);
            stages?.Add(stage);
            completedStage?.Invoke(stage);

            return value;
        }
    }

    private static async Task<GraphScaleRead> ReadAsync(
        GraphScope<long, long, long> graph,
        CancellationToken cancellationToken
    )
    {
        var forward = await graph.CanReachAsync(1L, 3L, cancellationToken);
        var reverse = await graph.CanReachAsync(3L, 1L, cancellationToken);
        var path = await graph
            .PathsBetween(1L, 3L)
            .ShortestAsync(cancellationToken);

        return new GraphScaleRead(forward, reverse, path.Path?.Count);
    }

    private static string MySqlNumbers()
    {
        const string digits = """
            (SELECT 0 AS d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3
            UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7
            UNION ALL SELECT 8 UNION ALL SELECT 9)
            """;

        // WHY: Six finite digit relations seed 100,004 nodes without recursion-depth settings,
        // per-row network traffic or a persistent helper table on either MySQL family.
        return $"""
            SELECT 1+a.d+10*b.d+100*c.d+1000*d.d+10000*e.d+100000*f.d AS n
            FROM {digits} a
            CROSS JOIN {digits} b
            CROSS JOIN {digits} c
            CROSS JOIN {digits} d
            CROSS JOIN {digits} e
            CROSS JOIN {digits} f
            """;
    }
}

internal sealed class GraphScalabilityAccess : GraphAccess<long, long, long>;

internal sealed class GraphScaleInstance
{
    public long Id { get; set; }
}

internal sealed class GraphScaleNode
{
    public long GraphId { get; set; }
    public long Id { get; set; }
}

internal sealed class GraphScaleEdge
{
    public long GraphId { get; set; }
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Payload { get; set; } = "seed";
}

internal sealed record GraphScaleRead(
    bool Forward,
    bool Reverse,
    int? Hops
);

internal sealed record GraphScaleOutcome(
    GraphScaleRead Cold,
    GraphScaleRead Warm,
    GraphScaleRead Final,
    long Neighbors,
    int PageSize,
    long? TotalCount,
    long[] PageKeys,
    GraphAddOutcome Added,
    GraphRemoveOutcome Removed,
    int? ShortcutHops,
    int HostAdded,
    int HostUpdated,
    int HostRemoved,
    bool HostVisible,
    bool HostReplacementVisible,
    long AuthoritativeEdges,
    long AuthoritativeNodes
);

internal sealed record GraphScaleStage(
    string Name,
    IReadOnlyDictionary<string, long> Native
);

/// <summary>Checks the shared workload contract without a test-framework or measurement dependency.</summary>
internal static class GraphScaleExpectations
{
    /// <summary>Returns the first violated semantic field, or null for the complete expected result.</summary>
    internal static string? Mismatch(
        GraphScaleOutcome result,
        int edges
    )
    {
        var mismatch = result switch
        {
            { Cold.Forward: false } => "cold forward reachability",
            { Cold.Reverse: true } => "cold reverse reachability",
            { Cold.Hops: not 2 } => "cold shortest hops",
            _ when result.Warm != result.Cold => "warm read",
            _ when result.Final != result.Cold => "final read",
            _ when result.Neighbors != edges - 2L => "neighbor count",
            { PageSize: not 50 } => "page size",
            _ when result.TotalCount != edges - 2L => "page total count",
            { PageKeys.Length: not 50 } => "page key count",
            { Added: not GraphAddOutcome.Added } => "local insertion",
            { Removed: not GraphRemoveOutcome.Removed } => "local removal",
            { ShortcutHops: not 1 } => "shortcut hops",
            { HostAdded: not 1 } => "Host insertion",
            { HostUpdated: not 1 } => "Host update",
            { HostRemoved: not 1 } => "Host removal",
            { HostVisible: false } => "Host insertion visibility",
            { HostReplacementVisible: false } => "Host replacement visibility",
            _ when result.AuthoritativeEdges != edges => "authoritative edge count",
            _ when result.AuthoritativeNodes != edges + 4L => "authoritative node count",
            _ => null,
        };

        if (mismatch is not null)
        {
            return mismatch;
        }

        // WHY: Compare each returned key with its expected ordinal and report the first mismatch.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < result.PageKeys.Length; index++)
        {
            if (result.PageKeys[index] != index + 6L)
            {
                return "page key order and identity";
            }
        }

        return null;
    }
}
