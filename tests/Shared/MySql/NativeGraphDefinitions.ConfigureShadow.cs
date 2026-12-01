namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal static partial class NativeGraphDefinitions
{
    internal static void ConfigureShadow(
        ModelBuilder model
    ) => ConfigureNamedIdentity(model, false);

    internal static void ConfigureField(
        ModelBuilder model
    ) => ConfigureNamedIdentity(model, true);

    private static void ConfigureNamedIdentity(
        ModelBuilder model,
        bool field
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeEdge>()
            .ToTable("NativeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);

        if (field)
        {
            model
                .Entity<NativeFieldNode>()
                .ToTable("FieldNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<NativeFieldNode>()
                .Property<long>("_identity")
                .HasField("_identity")
                .HasColumnName("Canonical")
                .ValueGeneratedNever();
        }
        else
        {
            model
                .Entity<NativeNode>()
                .ToTable("ShadowNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<NativeNode>()
                .Ignore(row => row.Id);

            model
                .Entity<NativeNode>()
                .Property<long>("Canonical")
                .ValueGeneratedNever();

            model
                .Entity<NativeNode>()
                .Property(row => row.Payload)
                .HasMaxLength(1024);
        }

        model.HasGraph<NativeDirectedGraph>(graph =>
        {
            graph
                .HasIdentity(
                    field
                        ? "native.field"
                        : "native.shadow")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));

            if (field)
            {
                graph.Nodes<NativeFieldNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey<long>("_identity"));
            }
            else
            {
                graph.Nodes<NativeNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey<long>("Canonical"));
            }

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    internal static void ConfigureInnoDbRules(
        ModelBuilder model
    ) => ConfigureRules(model, "InnoDB");

    internal static void ConfigureMyIsamRules(
        ModelBuilder model
    ) => ConfigureRules(model, "MyISAM");

    private static void ConfigureRules(
        ModelBuilder model,
        string engine
    )
    {
        ConfigureScalar(model);
        model
            .Entity<NativeAccessRule>()
            .ToTable("NativeAccessRules")
            .UseStorageEngine(engine)
            .HasKey(row => row.Id);
    }

    internal static void ConfigureSharedBoth(
        ModelBuilder model
    )
    {
        ConfigureShared(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(
            "UnselectedNodes",
            node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)));
    }
}
