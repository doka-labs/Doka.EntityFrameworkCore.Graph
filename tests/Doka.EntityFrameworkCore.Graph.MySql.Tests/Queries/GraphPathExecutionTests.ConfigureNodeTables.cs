namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPathExecutionTests
{
    private static void ConfigureNodeTables(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("PathGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeNode>()
            .ToTable("PathNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeNode>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);
    }

    internal static void ConfigureUndirected(
        ModelBuilder model
    ) => ConfigureOrientation<UndirectedPathGraph>(model, false);

    private static void ConfigureMixed(
        ModelBuilder model
    ) => ConfigureOrientation<MixedPathGraph>(model, true);

    private static void ConfigureOrientation<TGraph>(
        ModelBuilder model,
        bool mixed
    )
        where TGraph : GraphAccess
    {
        ConfigureNodeTables(model);
        model
            .Entity<OrientationEdge>()
            .ToTable("PathOrientationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OrientationEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<TGraph>(graph =>
        {
            graph
                .HasIdentity(
                    mixed
                        ? "native.path.mixed"
                        : "native.path.undirected")
                .AllowSelfEdges();

            if (mixed)
            {
                graph.IsMixed();
            }
            else
            {
                graph.IsUndirected();
            }

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<OrientationEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId);

                if (mixed)
                {
                    edge.HasKind(row => row.Kind);
                }
            });
        });
    }

    private static void ConfigureParallel(
        ModelBuilder model
    )
    {
        ConfigureNodeTables(model);
        model
            .Entity<ParallelEdge>()
            .ToTable("PathParallelEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ParallelEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ParallelEdge>()
            .Property(row => row.Id)
            .HasConversion<PathEdgeIdConverter>();

        model.HasGraph<ParallelPathGraph>(graph =>
        {
            graph
                .HasIdentity("native.path.parallel")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ParallelEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigurePaged(
        ModelBuilder model
    )
    {
        ConfigureNodeTables(model);
        model
            .Entity<PageFirstEdge>()
            .ToTable("PathPageFirstEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PageFirstEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PageSecondEdge>()
            .ToTable("PathPageSecondEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PageSecondEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<PagedPathGraph>(graph =>
        {
            graph
                .HasIdentity("native.path.paged")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<PageFirstEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Edges<PageSecondEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private readonly record struct SimpleCase(
        string Profile,
        long From,
        long To,
        int MinimumHops
    );

    private readonly record struct LiteralEdge(
        long From,
        long To,
        EdgeKind Kind
    );

    private readonly record struct ParallelOriginal(
        PathEdgeId Id,
        long From,
        long To
    );

    /// <summary>An independent logical multiedge identity, unrelated to the host's physical locator.</summary>
    /// <param name="Value">The logical edge value retained in typed path witnesses.</param>
    public readonly record struct PathEdgeId(
        long Value
    );

    /// <summary>Maps the explicit logical edge wrapper through the host's ordinary EF converter.</summary>
    public sealed class PathEdgeIdConverter : ValueConverter<PathEdgeId, long>
    {
        /// <summary>Preserves the independent logical ID in its native long column.</summary>
        public PathEdgeIdConverter()
            : base(value => value.Value, value => new PathEdgeId(value)) { }
    }

    /// <summary>The undirected simple graph exercised through public path terminals.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UndirectedPathGraph : GraphAccess<long, long>;

    /// <summary>The mixed simple graph with an actual mapped direction discriminator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MixedPathGraph : GraphAccess<long, long>;

    /// <summary>The multigraph retaining typed independent edge IDs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParallelPathGraph : GraphAccess<long, long, PathEdgeId>;

    /// <summary>The simple graph whose originals span two physical edge sources.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PagedPathGraph : GraphAccess<long, long>;

    /// <summary>An ordinary stored original whose endpoint order must survive undirected traversal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OrientationEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public OrientationEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored first endpoint.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored second endpoint.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the stored direction kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>An original with independent logical identity and a separate physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParallelEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public ParallelEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent logical ID.</summary>
        public PathEdgeId Id { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>The first independently located physical original relation in the paged graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PageFirstEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public PageFirstEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator within this source.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>The second physical original relation, allowed to reuse first-source locator values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PageSecondEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public PageSecondEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator within this source.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }
}
