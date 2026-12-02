namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V01/V03/V04 with full broad converted identities and real atomic upkeep.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Identity", "V01", "V03", "V04")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class IdentityLayoutBenchmarks : NativeBenchmarkCase
{
    /// <summary>Gets or sets the physical layout; each BDN case owns only its selected schema.</summary>
    [Params("native", "nodes", "originals", "both")]
    public string Layout { get; set; } = "native";

    /// <summary>Gets or sets the complete public operation measured after fixed authoritative setup.</summary>
    [Params("read", "local-write", "host-save", "rebuild")]
    public string Operation { get; set; } = "read";

    /// <summary>Gets or sets the broad-key chain population.</summary>
    [Params(16, 48)]
    public int Nodes { get; set; } = 16;

    private string SelectedLayout => (IsReference, Layout) switch
    {
        (false, _) => Layout,
        (true, "native") => "direct",
        _ => "native",
    };

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        Operation switch { "read" => Nodes, "local-write" => 0, "host-save" => 1, _ => Nodes - 1 },
        cancellationToken
    );

    private protected override void Configure(
        ModelBuilder model
    )
    {
        ConfigureHost(model);
        ConfigureGraph(model);
    }

    private void ConfigureHost(
        ModelBuilder model
    )
    {
        model
            .Entity<WideInstance>()
            .ToTable("WideInstances")
            .HasKey(row => row.Id);

        model
            .Entity<WideInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<WideNode>()
            .ToTable("WideNodes");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .ValueGeneratedNever();

        var edge = model
            .Entity<WideEdge>()
            .ToTable("WideEdges");

        edge.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        edge
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .ValueGeneratedNever();

        edge
            .Property(row => row.Source)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160);

        edge
            .Property(row => row.Target)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160);

        if (!Engine.StartsWith("postgres", StringComparison.Ordinal)
            && !Engine.StartsWith("sqlite", StringComparison.Ordinal))
        {
            node
                .Property(row => row.Id)
                .UseCollation("utf8mb4_unicode_ci");

            edge
                .Property(row => row.Id)
                .UseCollation("utf8mb4_unicode_ci");

            edge
                .Property(row => row.Source)
                .UseCollation("utf8mb4_unicode_ci");

            edge
                .Property(row => row.Target)
                .UseCollation("utf8mb4_unicode_ci");
        }
    }

    private void ConfigureGraph(
        ModelBuilder model
    )
    {
        model.HasGraph<WideGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<WideInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<WideNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<WideEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            if (SelectedLayout != "direct")
            {
                graph.Adjacency(storage =>
                {
                    storage.ToTables("WideAdj");

                    if (SelectedLayout is "nodes" or "both")
                    {
                        storage.CompactNodeReferences();
                    }

                    if (SelectedLayout is "originals" or "both")
                    {
                        storage.CompactOriginalReferences();
                    }
                });
            }
        });
    }

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "WideInstances", [("Id", 7L)], cancellationToken);

        for (var index = 1; index <= Nodes; index++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "WideNodes",
                [
                    ("GraphId", 7L), ("Id", Key(index)
                        .Value),
                ],
                cancellationToken
            );
        }

        for (var index = 1; index < Nodes; index++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "WideEdges",
                [
                    ("GraphId", 7L), ("Id", Original(index)
                        .Value),
                    ("Source", Key(index)
                        .Value),
                    ("Target", Key(index + 1)
                        .Value),
                ],
                cancellationToken
            );
        }

        if (SelectedLayout != "direct")
        {
            await using var transaction =
                await host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);

            await host
                .Graph<WideGraph>()
                .InGraph(7L)
                .Structural()
                .Maintenance()
                .RebuildAsync(
                    cancellationToken: cancellationToken);

            await transaction.CommitAsync(cancellationToken: cancellationToken);
        }
    }

    /// <summary>Includes complete identity resolution, original witnesses, native IO and rollback cleanup.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private Task<long> Execute(
        CancellationToken cancellationToken
    ) => InFrameAsync(
        async (host, callbackCancellationToken) =>
        {
            var graph = host
                .Graph<WideGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1_000_000 });

            if (Operation == "rebuild")
            {
                // WHY: The direct representation has no derived rebuild; its reference scans the same originals.
                if (SelectedLayout == "direct")
                {
                    return await host
                        .Set<WideEdge>()
                        .LongCountAsync(cancellationToken: callbackCancellationToken);
                }

                await graph
                    .Maintenance()
                    .RebuildAsync(cancellationToken: callbackCancellationToken);

                return await host
                    .Set<WideEdge>()
                    .LongCountAsync(cancellationToken: callbackCancellationToken);
            }

            if (Operation == "local-write")
            {
                var added = await graph
                    .Mutations()
                    .AddNamedEdgeAsync(
                        Original(Nodes + 1),
                        new EdgeInput<NativeCode>(Key(1), Key(Nodes)),
                        cancellationToken: callbackCancellationToken);

                var removed = await graph
                    .Mutations()
                    .Edge(Original(Nodes + 1))
                    .RemoveAsync(
                        cancellationToken: callbackCancellationToken);

                return (long)added.Outcome + (long)removed.Outcome;
            }

            if (Operation == "host-save")
            {
                host.Add(
                    new WideEdge
                    {
                        GraphId = 7,
                        Id = Original(Nodes + 1),
                        Source = Key(1),
                        Target = Key(Nodes),
                    });

                return await host.SaveGraphHostChangesAsync(
                    host.SaveChangesAsync,
                    cancellationToken: callbackCancellationToken);
            }

            var forward = await graph.CanReachAsync(Key(1), Key(Nodes), cancellationToken: callbackCancellationToken);
            var reverse = await graph.CanReachAsync(Key(Nodes), Key(1), cancellationToken: callbackCancellationToken);
            var path = await graph
                .PathsBetween(Key(1), Key(Nodes))
                .ShortestAsync(
                    cancellationToken: callbackCancellationToken);

            return (forward
                    ? 1
                    : 0)
                + (reverse
                    ? 1
                    : 0)
                + (path.Path?.Count ?? 0);
        },
        cancellationToken);

    private static NativeCode Key(
        int index
    ) => new(
        "node-r\u00e9sum\u00e9-"
        + new string('x', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture));

    private static NativeCode Original(
        int index
    ) => new(
        "edge-r\u00e9sum\u00e9-"
        + new string('y', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture));

    /// <summary>Preserves full native broad node and original identities without surrogate Host locators.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideGraph : GraphAccess<long, NativeCode, NativeCode>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideNode
    {
        public long GraphId { get; set; }
        public NativeCode Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideEdge
    {
        public long GraphId { get; set; }
        public NativeCode Id { get; set; }
        public NativeCode Source { get; set; }
        public NativeCode Target { get; set; }
    }
}
