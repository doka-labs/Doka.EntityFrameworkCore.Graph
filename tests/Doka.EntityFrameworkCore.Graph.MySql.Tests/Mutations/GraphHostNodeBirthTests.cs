namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies actual Host node births and dependent originals within the same admitted save.</summary>
public sealed partial class GraphHostNodeBirthTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostNodeBirthTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static void ConfigureKnown(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<KnownBirthGraph>(graph =>
        {
            graph
                .HasIdentity("host.birth.known")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Adjacency(storage => storage
                .ToTables("HostBirth_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void ConfigureGenerated(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<GeneratedHostNode>()
            .ToTable("GeneratedHostNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.StorageId,
                row.Slot,
            });

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Slot)
            .ValueGeneratedNever();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Id)
            .HasDefaultValueSql("UUID_SHORT()")
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Name)
            .HasMaxLength(40);

        model
            .Entity<GeneratedHostEdge>()
            .ToTable("GeneratedHostEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GeneratedHostEdge>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<GeneratedHostEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<GeneratedBirthGraph>(graph =>
        {
            graph
                .HasIdentity("host.birth.generated")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<GeneratedHostNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Name != "excluded"));

            graph.Edges<GeneratedHostEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Adjacency(storage => storage
                .ToTables("GeneratedBirth_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    /// <summary>Declares known logical Host keys with generated physical locators.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KnownBirthGraph : GraphAccess<long, long>;

    /// <summary>Declares generated logical Host keys and genuine dependent output propagation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GeneratedBirthGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedHostNode : INativeHostEntity
    {
        public GeneratedHostNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long StorageId { get; set; }
        public long Slot { get; set; }
        public long Id { get; set; }
        public long GraphId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedHostEdge : INativeHostEntity
    {
        public GeneratedHostEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long Id { get; set; }
        public long GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public GeneratedHostNode Source { get; set; } = null!;
        public GeneratedHostNode Target { get; set; } = null!;
    }
}
