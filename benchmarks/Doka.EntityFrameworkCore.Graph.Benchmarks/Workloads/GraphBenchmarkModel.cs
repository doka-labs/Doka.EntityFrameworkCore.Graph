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
        ConfigureHost(model);
        ConfigureSections(model, temporal);
        ConfigureGraph(model, installed, temporal);
    }

    private static void ConfigureHost(
        ModelBuilder model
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
    }

    private static void ConfigureSections(
        ModelBuilder model,
        bool temporal
    )
    {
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
    }

    private static void ConfigureGraph(
        ModelBuilder model,
        bool installed,
        bool temporal
    )
    {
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
