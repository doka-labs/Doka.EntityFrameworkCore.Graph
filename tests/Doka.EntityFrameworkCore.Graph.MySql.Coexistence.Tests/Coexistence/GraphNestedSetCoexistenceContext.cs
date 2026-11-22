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

/// <summary>Keeps each real server capability and registration-order model independent in a matrix process.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphNestedSetCoexistenceModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is GraphNestedSetCoexistenceContext coexistence
        ? (context.GetType(), coexistence.EngineVersion, coexistence.NestedSetFirst, designTime)
        : (context.GetType(), designTime);
}

/// <summary>Supplies ordinary scalar host properties to the published NestedSet role builder.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CoexistenceTreeNode
{
    /// <summary>Gets or sets the native-generated node key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete unscoped tree identity.</summary>
    public Guid TreeId { get; set; }

    /// <summary>Gets or sets the nullable parent key, with null identifying the root.</summary>
    public long? ParentId { get; set; }

    /// <summary>Gets or sets the inclusive left boundary.</summary>
    public long Left { get; set; }

    /// <summary>Gets or sets the inclusive right boundary.</summary>
    public long Right { get; set; }

    /// <summary>Gets or sets the root-relative depth.</summary>
    public int Depth { get; set; }

    /// <summary>Gets or sets the zero-based sibling position.</summary>
    public long Position { get; set; }

    /// <summary>Gets or sets the bounded required strict-order value.</summary>
    public string Name { get; set; } = string.Empty;
}
