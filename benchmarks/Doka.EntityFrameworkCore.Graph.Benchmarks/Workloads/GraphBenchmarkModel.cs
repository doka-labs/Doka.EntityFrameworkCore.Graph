namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Defines explicit native benchmark profiles over one fixed scalar Host schema.</summary>
internal static class GraphBenchmarkModel
{
    internal static readonly DateTime Epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    internal static readonly GraphDurations FixedDuration = new("benchmark.fixed");
    internal static readonly GraphDurations ProfileDuration = new("benchmark.profile");
    internal static readonly GraphCosts<long> LongCost = GraphCosts.Int64("benchmark.long");
    internal static readonly GraphCosts<decimal> DecimalCost = GraphCosts.Decimal("benchmark.decimal");
    internal static readonly GraphSignedCosts<long> SignedCost = GraphCosts.SignedInt64("benchmark.signed");

    internal static readonly GraphSignedCosts<decimal> SignedDecimalCost =
        GraphCosts.SignedDecimal("benchmark.signed.decimal");

    internal static void Configure(
        ModelBuilder model,
        bool installed = false,
        bool temporal = false
    )
    {
        var instance = model
            .Entity<BenchmarkInstance>()
            .ToTable("BenchmarkInstances");

        instance.HasKey(row => row.Id);
        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<BenchmarkNode>()
            .ToTable("BenchmarkNodes");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edge = model
            .Entity<BenchmarkEdge>()
            .ToTable("BenchmarkEdges");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        edge
            .Property(row => row.LongCost)
            .HasDefaultValue(1L);

        edge
            .Property(row => row.DecimalCost)
            .HasPrecision(57, 28)
            .HasDefaultValue(1m);

        edge
            .Property(row => row.SignedCost)
            .HasDefaultValue(1L);

        edge
            .Property(row => row.SignedDecimalCost)
            .HasPrecision(57, 28)
            .HasDefaultValue(1m);

        edge
            .Property(row => row.DurationTicks)
            .HasDefaultValue(20L);

        edge
            .Property(row => row.Start)
            .HasDefaultValue(Epoch);

        edge
            .Property(row => row.End)
            .HasDefaultValue(Epoch.AddDays(1));

        edge
            .Property(row => row.Payload)
            .HasMaxLength(80)
            .HasDefaultValue("seed");

        if (temporal)
        {
            var section = model
                .Entity<BenchmarkDurationSection>()
                .ToTable("BenchmarkSections");

            section.HasKey(row => row.Id);
            section
                .Property(row => row.Id)
                .ValueGeneratedOnAdd();

            section
                .Property(row => row.BaseDuration)
                .HasConversion<long>();
        }
        else
        {
            model.Ignore<BenchmarkDurationSection>();
        }

        model.HasGraph<BenchmarkGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<BenchmarkInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<BenchmarkNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<BenchmarkEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .Costs(LongCost, cost => cost.Read(row => row.LongCost))
                    .Costs(DecimalCost, cost => cost.Read(row => row.DecimalCost))
                    .Costs(SignedCost, cost => cost.Read(row => row.SignedCost))
                    .Costs(SignedDecimalCost, cost => cost.Read(row => row.SignedDecimalCost))
                    .HasData(BenchmarkGraph.Data, data => data.Map(value => value.Payload, row => row.Payload));

                if (temporal)
                {
                    source
                        .Validity(validity => validity.SingleInterval(row => row.Start, row => row.End))
                        .Durations(
                            FixedDuration,
                            duration => duration.Read(row => TimeSpan.FromTicks(row.DurationTicks)))
                        .Durations(
                            ProfileDuration,
                            duration => duration.Segments<BenchmarkDurationSection>(section =>
                                section
                                    .HasGraphKey(row => row.GraphId)
                                    .HasEdgeKey(row => row.EdgeId)
                                    .HasWindow(row => row.Start, row => row.End)
                                    .HasKind(row => row.Kind)
                                    .HasBaseDuration(row => row.BaseDuration)
                                    .HasLinearOrigin(row => row.Origin)
                                    .HasLinearRate(row => row.Change, row => row.Elapsed)));
                }
            });

            if (installed)
            {
                graph.UseInstalledWorksets("BenchmarkWork");
            }
        });
    }

    internal static async Task SeedAsync(
        DbContext host,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "BenchmarkInstances", [("Id", 7L)], cancellationToken);

        for (var index = 1; index <= nodes; index++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkNodes",
                [("Id", (long)index), ("GraphId", 7L)],
                cancellationToken
            );
        }

        for (var index = 1; index < nodes; index++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkEdges",
                [("Id", (long)index), ("GraphId", 7L), ("Source", (long)index), ("Target", index + 1L)],
                cancellationToken
            );
        }

        if (host.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            // WHY: Explicit fixture identities do not advance PostgreSQL's generated sequence.
            await host.Database.ExecuteSqlRawAsync(
                """
                SELECT setval(pg_get_serial_sequence('"BenchmarkEdges"','Id'),
                    (SELECT MAX("Id") FROM "BenchmarkEdges"),true)
                """,
                cancellationToken);
        }
    }
}

/// <summary>Names the benchmark's explicitly mapped scalar graph.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BenchmarkGraph : GraphAccess<long, long, long>
{
    /// <summary>Names the benchmark's explicitly mapped creation payload.</summary>
    public static GraphData<BenchmarkPayload> Data { get; } = new("benchmark.payload");
}

/// <summary>Supplies typed creation data independently of its structural edge input.</summary>
/// <param name="Payload">The Host value mapped onto the new original.</param>
public sealed record BenchmarkPayload(string Payload);

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkInstance
{
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkNode
{
    public long Id { get; set; }
    public long GraphId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkEdge
{
    public long Id { get; set; }
    public long GraphId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public long LongCost { get; set; } = 1;
    public decimal DecimalCost { get; set; } = 1;
    public long SignedCost { get; set; } = 1;
    public decimal SignedDecimalCost { get; set; } = 1;
    public long DurationTicks { get; set; } = 20;
    public DateTime Start { get; set; } = GraphBenchmarkModel.Epoch;
    public DateTime End { get; set; } = GraphBenchmarkModel.Epoch.AddDays(1);
    public string Payload { get; set; } = "seed";
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkDurationSection
{
    public long Id { get; set; }
    public long GraphId { get; set; }
    public long EdgeId { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime Origin { get; set; }
    public long Change { get; set; }
    public long Elapsed { get; set; } = 1;
}
