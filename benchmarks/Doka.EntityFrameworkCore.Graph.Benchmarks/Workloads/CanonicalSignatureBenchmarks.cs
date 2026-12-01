namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V02 native undirected canonical uniqueness against the complete directed pair guard.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Canonical", "V02")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class CanonicalSignatureBenchmarks : NativeBenchmarkCase
{
    private string SelectedLayout => IsReference
        ? "pair-guard"
        : "canonical";

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        (long)GraphAddOutcome.AlreadyPresent,
        cancellationToken
    );

    private protected override void Configure(
        ModelBuilder model
    )
    {
        if (Engine.StartsWith("postgres", StringComparison.Ordinal)
            || Engine.StartsWith("sqlite", StringComparison.Ordinal))
        {
            throw new NotSupportedException("The retained canonical-signature comparison is MySQL/MariaDB-specific.");
        }

        model
            .Entity<CanonicalInstance>()
            .ToTable("CanonicalInstances")
            .HasKey(row => row.Id);

        model
            .Entity<CanonicalInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<CanonicalNode>()
            .ToTable("CanonicalNodes");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Id)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .ValueGeneratedNever();

        var edge = model
            .Entity<CanonicalEdge>()
            .ToTable("CanonicalEdges");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Source)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        edge
            .Property(row => row.Target)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        if (SelectedLayout == "canonical")
        {
            edge
                .Property<string>("Low")
                .HasMaxLength(160)
                .UseCollation("utf8mb4_unicode_ci")
                .HasComputedColumnSql("LEAST(`Source`,`Target`)", stored: true);

            edge
                .Property<string>("High")
                .HasMaxLength(160)
                .UseCollation("utf8mb4_unicode_ci")
                .HasComputedColumnSql("GREATEST(`Source`,`Target`)", stored: true);

            edge
                .HasIndex("GraphId", "Low", "High")
                .IsUnique();
        }

        model.HasGraph<CanonicalGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            graph.Instances<CanonicalInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<CanonicalNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<CanonicalEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            if (SelectedLayout == "pair-guard")
            {
                graph.Adjacency(storage => storage.ToTables("CanonicalAdj"));
            }
        });
    }

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "CanonicalInstances", [("Id", 7L)], cancellationToken);
        await BenchmarkSeed.InsertAsync(host, "CanonicalNodes", [("GraphId", 7L), ("Id", "A")], cancellationToken);
        await BenchmarkSeed.InsertAsync(host, "CanonicalNodes", [("GraphId", 7L), ("Id", "B")], cancellationToken);

        if (SelectedLayout == "pair-guard")
        {
            await using var transaction =
                await host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);

            await host
                .Graph<CanonicalGraph>()
                .InGraph(7L)
                .Structural()
                .Maintenance()
                .RebuildAsync(
                    cancellationToken: cancellationToken);

            await transaction.CommitAsync(cancellationToken: cancellationToken);
        }
    }

    /// <summary>Creates one protected undirected original, resolves its reverse, then removes it.</summary>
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
                .Graph<CanonicalGraph>()
                .InGraph(7L)
                .Structural();

            await graph
                .Mutations()
                .AddEdgeAsync("A", "B", cancellationToken: callbackCancellationToken);

            var reverse = await graph
                .Mutations()
                .AddEdgeAsync("B", "A", cancellationToken: callbackCancellationToken);

            await graph
                .Mutations()
                .Edge("A", "B")
                .RemoveAsync(cancellationToken: callbackCancellationToken);

            return (long)reverse.Outcome;
        },
        cancellationToken
    );

    /// <summary>Names the complete native simple-undirected benchmark mapping.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CanonicalGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CanonicalInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CanonicalNode
    {
        public long GraphId { get; set; }
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CanonicalEdge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
    }
}
