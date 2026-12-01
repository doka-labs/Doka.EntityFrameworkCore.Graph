namespace Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests;

/// <summary>Composes the real published extensions without selecting optional Graph save proofs.</summary>
internal sealed class GraphNestedSetCoexistenceContext : DbContext
{
    private GraphNestedSetCoexistenceContext(
        DbContextOptions<GraphNestedSetCoexistenceContext> options,
        Version engineVersion,
        bool nestedSetFirst
    ) : base(options)
    {
        EngineVersion = engineVersion;
        NestedSetFirst = nestedSetFirst;
    }

    internal Version EngineVersion { get; }
    internal bool NestedSetFirst { get; }

    /// <summary>Uses the fixture's transport and ownership while preserving the native callback order.</summary>
    internal static GraphNestedSetCoexistenceContext Create(
        NativeDatabase database,
        bool nestedSetFirst
    )
    {
        var options = new DbContextOptionsBuilder<GraphNestedSetCoexistenceContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider =>
            {
                // WHY: The transport must not register Graph before this callback in the NestedSet-first case.
                if (nestedSetFirst)
                {
                    provider
                        .UseNestedSets()
                        .UseGraphs();
                }
                else
                {
                    provider
                        .UseGraphs()
                        .UseNestedSets();
                }
            },
            configureServices: static services => services.Replace(
                ServiceDescriptor.Singleton<IModelCacheKeyFactory, GraphNestedSetCoexistenceModelCacheKeyFactory>()));

        var context = new GraphNestedSetCoexistenceContext(
            options.Options,
            database.Target.ServerVersion,
            nestedSetFirst);

        database.TrackContext(context);

        return context;
    }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        NativeGraphDefinitions.ConfigureScalar(modelBuilder);
        var entity = modelBuilder.Entity<CoexistenceTreeNode>();
        entity
            .ToTable("CoexistenceTreeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        entity
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        entity
            .Property(row => row.Name)
            .HasMaxLength(64)
            .IsRequired();

        entity.HasNestedSet(tree => tree
            .HasNodeKey(row => row.Id)
            .HasTreeId(row => row.TreeId)
            .HasParent(row => row.ParentId)
            .HasBounds(row => row.Left, row => row.Right)
            .HasDepth(row => row.Depth)
            .HasPosition(row => row.Position)
            .OrderBy(row => row.Name)
            .HasOrderMode(NestedSetOrderMode.Strict));
    }
}
