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
    public sealed class WidePhysicalGraph : GraphAccess<long, NativeCode, NativeCode>;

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
