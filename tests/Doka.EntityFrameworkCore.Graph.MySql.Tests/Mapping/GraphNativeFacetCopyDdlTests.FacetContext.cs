namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFacetCopyDdlTests
{
    /// <summary>Exposes an independent native Host model to the C# snapshot and runtime-model generators.</summary>
    public sealed class FacetContext<TKey, TDomain, TGraph>
        : DbContext
        where TKey : notnull
    {
        private ServiceProvider? _ownedServices;

        /// <summary>Initializes the service with the borrowed Host context.</summary>
        /// <param name="options">The selected native provider options.</param>
        public FacetContext(
            DbContextOptions<FacetContext<TKey, TDomain, TGraph>> options
        )
            : base(options) { }

        /// <summary>Owns the native services selected by the offline profile factory.</summary>
        internal FacetContext(
            DbContextOptions<FacetContext<TKey, TDomain, TGraph>> options,
            ServiceProvider ownedServices
        ) : this(options)
        {
            _ownedServices = ownedServices;
        }

        /// <inheritdoc />
        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                Interlocked
                    .Exchange(ref _ownedServices, null)
                    ?.Dispose();
            }
        }

        /// <inheritdoc />
        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                if (Interlocked.Exchange(ref _ownedServices, null) is { } services)
                {
                    await services.DisposeAsync();
                }
            }
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .HasCharSet("utf8mb4")
                .UseCollation("utf8mb4_bin");

            var columnType = true switch
            {
                _ when typeof(TDomain) == typeof(BinaryDomain) => "varbinary(16)",
                _ when typeof(TDomain) == typeof(EnumDomain) =>
                    "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
                _ => "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            };

            var nodes = modelBuilder.Entity<FacetNode<TKey>>();
            nodes
                .ToTable("CopyNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(node => node.Id);

            nodes
                .Property(node => node.Id)
                .ValueGeneratedNever();

            nodes
                .Property(node => node.Value)
                .HasColumnType(columnType)
                .IsRequired();

            var edges = modelBuilder.Entity<FacetEdge<TKey>>();
            edges
                .ToTable("CopyEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(edge => edge.Id);

            edges
                .Property(edge => edge.Id)
                .ValueGeneratedNever();

            edges
                .Property(edge => edge.Source)
                .HasColumnType(columnType)
                .IsRequired();

            edges
                .Property(edge => edge.Target)
                .HasColumnType(columnType)
                .IsRequired();

            if (typeof(TGraph) != typeof(NoGraph))
            {
                modelBuilder.HasGraph<FacetGraph<TKey>>(graph =>
                {
                    graph
                        .HasIdentity("native.facet.copy")
                        .FixedInstance(1L)
                        .IsDirected();

                    graph.Nodes<FacetNode<TKey>>(node => node.HasNodeKey(row => row.Value));
                    graph.Edges<FacetEdge<TKey>>(edge => edge
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target));

                    graph.Adjacency(adjacency => adjacency.ToTables("CopyAdj"));
                    graph.UseInstalledWorksets("CopyWork");
                });
            }
        }
    }
}
