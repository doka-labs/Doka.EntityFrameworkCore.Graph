namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

public partial class NativeNodeIndexMaintenanceBenchmarks
{
    private MaintenanceContext CreateHost(
        NativeCommandProbe? probe
    )
    {
        DbContextOptions<TContext> Options<TContext>(
            DbContextOptions<TContext> options
        )
            where TContext : DbContext => probe is null
            ? options
            : new DbContextOptionsBuilder<TContext>(options).AddInterceptors(probe)
                .Options;

        if (IsReference)
        {
            return Database.CreateContext<UnindexedContext>(options => new UnindexedContext(Options(options)));
        }

        // WHY: Distinct closed context types keep EF model caches independent across qualification cases.
        return Indexes switch
        {
            "Kd" => CreateIndexed<SpatialOnly>(),
            "Ordered" => CreateIndexed<OrderedOnly>(),
            "Both" => CreateIndexed<Combined>(),
            _ => throw new InvalidOperationException("The maintenance profile is unknown."),
        };

        MaintenanceContext CreateIndexed<TProfile>() => Storage switch
        {
            GraphNodeIndexStorage.Process => Database.CreateContext<ProcessContext<TProfile>>(options
                => new ProcessContext<TProfile>(Options(options))),
            GraphNodeIndexStorage.Database => Database.CreateContext<PersistentContext<TProfile>>(options
                => new PersistentContext<TProfile>(Options(options))),
            _ => throw new InvalidOperationException("The native index storage profile is unknown."),
        };
    }

    private static void ConfigureModel(
        ModelBuilder model,
        GraphNodeIndexStorage? storage,
        bool mysql,
        string indexes
    )
    {
        var instance = model
            .Entity<MaintenanceInstance>()
            .ToTable("NodeIndexMaintenanceInstances");

        instance.HasKey(row => row.Id);
        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<MaintenanceNode>()
            .ToTable("NodeIndexMaintenanceNodes");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (mysql)
        {
            instance.UseStorageEngine("InnoDB");
            node.UseStorageEngine("InnoDB");
        }

        model.HasGraph<MaintenanceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<MaintenanceInstance>(owner => owner.HasGraphKey(row => row.Id));
            graph.Nodes<MaintenanceNode>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id);

                if (storage is { } spatial
                    && indexes is "Kd" or "Both")
                {
                    source.HasKdIndex(
                        "spatial",
                        index => index
                            .UseStorage(spatial)
                            .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                            .Where(row => row.Active)
                            .Axis(row => row.X));
                }

                if (storage is { } ordered
                    && indexes is "Ordered" or "Both")
                {
                    source.HasOrderedIndex<long>(
                        "ordered",
                        index => index
                            .UseStorage(ordered)
                            .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                            .Where(row => row.Active)
                            .Key(row => row.Rank));
                }
            });
        });
    }

    private sealed class SpatialOnly;

    private sealed class OrderedOnly;

    private sealed class Combined;

    private abstract class MaintenanceContext : DbContext
    {
        protected MaintenanceContext(
            DbContextOptions options
        ) : base(options) { }

        protected abstract GraphNodeIndexStorage? IndexStorage { get; }

        protected virtual string IndexProfile => "Both";

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureModel(
            modelBuilder,
            IndexStorage,
            Database.ProviderName is "Doka.EntityFrameworkCore.MySql",
            IndexProfile);
    }

    private sealed class UnindexedContext : MaintenanceContext
    {
        internal UnindexedContext(
            DbContextOptions<UnindexedContext> options
        ) : base(options) { }

        protected override GraphNodeIndexStorage? IndexStorage => null;
    }

    private abstract class IndexedContext<TProfile> : MaintenanceContext
    {
        protected IndexedContext(
            DbContextOptions options
        ) : base(options) { }

        protected override string IndexProfile => typeof(TProfile) switch
        {
            var profile when profile == typeof(SpatialOnly) => "Kd",
            var profile when profile == typeof(OrderedOnly) => "Ordered",
            var profile when profile == typeof(Combined) => "Both",
            _ => throw new InvalidOperationException("The maintenance profile is unknown."),
        };
    }

    private sealed class ProcessContext<TProfile> : IndexedContext<TProfile>
    {
        internal ProcessContext(
            DbContextOptions<ProcessContext<TProfile>> options
        ) : base(options) { }

        protected override GraphNodeIndexStorage? IndexStorage => GraphNodeIndexStorage.Process;
    }

    private sealed class PersistentContext<TProfile> : IndexedContext<TProfile>
    {
        internal PersistentContext(
            DbContextOptions<PersistentContext<TProfile>> options
        ) : base(options) { }

        protected override GraphNodeIndexStorage? IndexStorage => GraphNodeIndexStorage.Database;
    }

    /// <summary>Names the graph used by the real EF maintenance comparison.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceGraph : GraphAccess<long, long>;

    /// <summary>Owns one explicit native graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceInstance
    {
        /// <summary>Gets or sets the graph-instance identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies the same Host update fields in indexed and unindexed profiles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceNode
    {
        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph-instance identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the spatial coordinate.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets the ordered key.</summary>
        public long Rank { get; set; }

        /// <summary>Gets or sets index membership.</summary>
        public bool Active { get; set; }
    }
}
