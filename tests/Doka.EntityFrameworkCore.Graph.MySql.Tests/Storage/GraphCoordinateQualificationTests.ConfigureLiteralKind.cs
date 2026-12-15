namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCoordinateQualificationTests
{
    // WHY: Edges point only at nodes of one fixed kind, so the node key family has a literal integer member.
    private static void ConfigureLiteralKind(
        ModelBuilder model
    )
    {
        ConfigureCompositeTables(model);

        var scope = GraphKey.Components(
            (NativeScopeKey key) => new
            {
                key.Tenant,
                key.Graph,
            },
            parts => new NativeScopeKey(parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (NativeNodeKey value) => new
            {
                value.Kind,
                value.Local,
            },
            parts => new NativeNodeKey(parts.Kind, parts.Local));

        model.HasGraph<NativeCompositeGraph>(graph =>
        {
            graph
                .HasIdentity("native.composite.literal-target")
                .IsDirected();

            graph.Instances<NativeCompositeInstance>(instance => instance.HasGraphKey(
                scope,
                row => new
                {
                    row.Tenant,
                    row.Graph,
                }));

            graph.Nodes<NativeCompositeNode>(node => node
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Local,
                    }));

            graph.Edges<NativeCompositeEdge>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = row.FromKind,
                        Local = row.FromLocal,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = 2,
                        Local = row.ToLocal,
                    }));
        });
    }

    private static void ConfigureCompositeTables(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeCompositeInstance>()
            .ToTable("CompositeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        model
            .Entity<NativeCompositeNode>()
            .ToTable("CompositeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeCompositeNode>()
            .Property(row => row.Local)
            .HasMaxLength(64);

        model
            .Entity<NativeCompositeEdge>()
            .ToTable("CompositeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.FromLocal)
            .HasMaxLength(64);

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.ToLocal)
            .HasMaxLength(64);
    }
}
