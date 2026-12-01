namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Maps Host family data and graph roles using public EF/Graph APIs and native provider storage.</summary>
public sealed class FamilyTreeContext : DbContext
{
    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="options">The Host's configured EF provider and Graph adapter options.</param>
    public FamilyTreeContext(
        DbContextOptions<FamilyTreeContext> options
    )
        : base(options) { }

    /// <summary>Gets the authoritative family instances.</summary>
    public DbSet<Family> Families => Set<Family>();

    /// <summary>Gets participating Host people, including people with no parentage relations.</summary>
    public DbSet<Person> People => Set<Person>();

    /// <summary>Gets authoritative direct parent-to-child relations.</summary>
    public DbSet<Parentage> Parentages => Set<Parentage>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ConfigureFamiliesAndPeople(modelBuilder);
        ConfigureParentages(modelBuilder);
        modelBuilder.HasGraph<FamilyTreeGraph>(ConfigureGraph);
    }

    private static void ConfigureFamiliesAndPeople(
        ModelBuilder modelBuilder
    )
    {
        var family = modelBuilder
            .Entity<Family>()
            .ToTable("Families");

        family.HasKey(row => row.Id);
        family
            .Property(row => row.Id)
            .ValueGeneratedNever();

        family
            .Property(row => row.Name)
            .HasMaxLength(200);

        var person = modelBuilder
            .Entity<Person>()
            .ToTable("People");

        person.HasKey(row => new
        {
            row.FamilyId,
            row.Id,
        });

        person
            .Property(row => row.FamilyId)
            .ValueGeneratedNever();

        person
            .Property(row => row.Id)
            .ValueGeneratedNever();

        person
            .Property(row => row.DisplayName)
            .HasMaxLength(200);

        person
            .HasOne<Family>()
            .WithMany()
            .HasForeignKey(row => row.FamilyId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureParentages(
        ModelBuilder modelBuilder
    )
    {
        var parentage = modelBuilder
            .Entity<Parentage>()
            .ToTable("Parentages");

        // WHY: The simple directed relationship already has a complete key. No additional edge
        // identity or provider-specific identity generator is needed to address one parent relation.
        parentage.HasKey(row => new
        {
            row.FamilyId,
            row.ParentId,
            row.ChildId,
        });

        parentage
            .Property(row => row.FamilyId)
            .ValueGeneratedNever();

        parentage
            .Property(row => row.ParentId)
            .ValueGeneratedNever();

        parentage
            .Property(row => row.ChildId)
            .ValueGeneratedNever();

        parentage
            .HasOne<Family>()
            .WithMany()
            .HasForeignKey(row => row.FamilyId)
            .OnDelete(DeleteBehavior.Restrict);

        parentage
            .HasOne<Person>()
            .WithMany()
            .HasForeignKey(row => new
            {
                row.FamilyId,
                Id = row.ParentId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        parentage
            .HasOne<Person>()
            .WithMany()
            .HasForeignKey(row => new
            {
                row.FamilyId,
                Id = row.ChildId,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureGraph(
        GraphModelBuilder<FamilyTreeGraph> graph
    )
    {
        // WHY: Parent -> child makes descendants forward reachability and ancestors reverse
        // reachability. A child can have several parents without duplicating its Person row.
        graph
            .HasIdentity("family-tree.parentage")
            .IsDirected();

        graph.Instances<Family>(source => source.HasGraphKey(row => row.Id));
        graph.HostNodes<Person>(source => source
            .HasGraphKey(row => row.FamilyId)
            .HasNodeKey(row => row.Id)
            .HasEntity(row => row));

        graph.Edges<Parentage>(source => source
            .HasGraphKey(row => row.FamilyId)
            .HasSource(row => row.ParentId)
            .HasTarget(row => row.ChildId));
    }
}
