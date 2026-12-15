namespace Doka.EntityFrameworkCore.Graph.Tests;

public static partial class MappingDefinitions
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    public static void ConfigureMalformedSimpleOwner(
        ModelBuilder model,
        GraphKind kind
    )
    {
        ConfigureMalformedSimpleOwnerTables(model);

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var node = GraphKey.Components(
            (OwnerAliasNodeKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new OwnerAliasNodeKey(parts.Kind, parts.LocalId));

        var edge = GraphKey.Components(
            (SimpleEdgeKey<OwnerAliasNodeKey> key) => new
            {
                A = key.First.Kind,
                B = key.First.LocalId,
                C = key.Second.Kind,
                D = key.Second.LocalId,
                E = key.First.ExtraKind,
            },
            parts => new SimpleEdgeKey<OwnerAliasNodeKey>(
                new OwnerAliasNodeKey(parts.A, parts.B),
                new OwnerAliasNodeKey(parts.C, parts.D),
                parts.E));

        model.HasGraph<OwnerMalformedGraph>(graph =>
        {
            if (kind == GraphKind.Undirected)
            {
                graph.IsUndirected();
            }
            else
            {
                graph.IsDirected();
            }

            graph.Instances<SourceScope>(row => row.HasGraphKey(
                scope,
                value => new
                {
                    value.TenantId,
                    value.SourceId,
                }));

            graph.Nodes<OwnerAliasNode>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasNodeKey(
                    node,
                    value => new
                    {
                        value.Kind,
                        value.LocalId,
                    }));

            graph.Edges<OwnerAliasEdge>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.TenantId,
                        value.SourceId,
                    })
                .HasSource(
                    node,
                    value => new
                    {
                        Kind = value.FromKind,
                        LocalId = value.FromLocalId,
                    })
                .HasTarget(
                    node,
                    value => new
                    {
                        Kind = value.ToKind,
                        LocalId = value.ToLocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<OwnerAliasWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            value => new
                            {
                                value.TenantId,
                                value.SourceId,
                            })
                        .HasEdgeKey(
                            edge,
                            value => new
                            {
                                A = value.FromKind,
                                B = value.FromLocalId,
                                C = value.ToKind,
                                D = value.ToLocalId,
                                E = value.WrongRoot,
                            })
                        .HasWindow(value => value.FromUtc, value => value.UntilUtc))));
        });
    }

    public static void ConfigureSimpleOwners(
        ModelBuilder model,
        GraphKind kind,
        bool shared = false,
        bool filtered = false,
        bool graphOwned = true,
        bool hostFiltered = false
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("OwnerScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<OwnerNode>()
            .ToTable("OwnerNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerWindow>()
            .ToTable("OwnerWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerWindow>()
            .Property(row => row.Direction)
            .HasConversion<byte>()
            .HasColumnName("edge_direction");

        model
            .Entity<OwnerWindow>()
            .Property(row => row.Participates)
            .HasDefaultValue(true);

        if (hostFiltered)
        {
            model
                .Entity<OwnerWindow>()
                .HasQueryFilter(row => row.Participates);
        }

        if (kind == GraphKind.Mixed)
        {
            model
                .Entity<OwnerMixedEdge>()
                .ToTable("OwnerMixedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<OwnerMixedEdge>()
                .Property(row => row.Direction)
                .HasConversion<byte>();

            DeclareOwnerGraph<OwnerMixedGraph>(model, kind, filtered, graphOwned);
        }
        else
        {
            model
                .Entity<OwnerFixedEdge>()
                .ToTable("OwnerFixedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            if (kind == GraphKind.Directed)
            {
                DeclareOwnerGraph<OwnerDirectedGraph>(model, kind, filtered, graphOwned);
            }
            else
            {
                DeclareOwnerGraph<OwnerUndirectedGraph>(model, kind, filtered, graphOwned);
            }

            if (shared)
            {
                if (kind == GraphKind.Directed)
                {
                    DeclareOwnerGraph<OwnerUndirectedGraph>(model, GraphKind.Undirected, false, graphOwned);
                }
                else
                {
                    DeclareOwnerGraph<OwnerDirectedGraph>(model, GraphKind.Directed, false, graphOwned);
                }
            }
        }
    }

    private static void ConfigureMalformedSimpleOwnerTables(
        ModelBuilder model
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("AliasScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<OwnerAliasNode>()
            .ToTable("AliasNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasNode>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasEdge>()
            .ToTable("AliasEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasEdge>()
            .Property(row => row.FromKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasEdge>()
            .Property(row => row.ToKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .ToTable("AliasWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.FromKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.ToKind)
            .HasConversion<byte>();

        model
            .Entity<OwnerAliasWindow>()
            .Property(row => row.WrongRoot)
            .HasConversion<byte>();
    }
}
