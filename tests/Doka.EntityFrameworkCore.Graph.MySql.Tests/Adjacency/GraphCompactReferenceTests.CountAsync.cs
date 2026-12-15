namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    private static Task<long> CountAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{Table(context, descriptor, role)}}""", cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool aliases,
        bool families = false
    )
    {
        ConfigureMapEntities(model);
        var scope = GraphKey.Components(
            (ScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new ScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        var originalKey = GraphKey.Components(
            (OriginalKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new OriginalKey(parts.Kind, parts.Name));

        if (named)
        {
            model.HasGraph<NamedMapGraph>(Definition);
        }
        else
        {
            model.HasGraph<SimpleMapGraph>(Definition);
        }

        // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
        // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<InstanceRow>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    Domain = (byte)2,
                    row.Tenant,
                    row.Graph,
                }));

            graph.HostNodes<NodeRow>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled));

            if (families)
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)4,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }
            else if (aliases)
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<OriginalA>(source =>
            {
                source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.From,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.To,
                        })
                    .WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        originalKey,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Edges<OriginalB>(source =>
            {
                source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.From,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            Name = row.To,
                        })
                    .WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        originalKey,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Adjacency(storage =>
            {
                storage.ToTables("MapAdj_");

                if (layout is "nodes" or "both")
                {
                    storage.CompactNodeReferences();
                }

                if (layout is "originals" or "both")
                {
                    storage.CompactOriginalReferences();
                }
            });
        }
    }

    private static void ConfigureFixed(
        ModelBuilder model
    )
    {
        Configure(model, "both", named: false, aliases: false);
        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        model.HasGraph<FixedMapGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges()
                .FixedInstance(7L);

            graph.HostNodes<NodeRow>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalA>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalB>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Adjacency(storage => storage
                .ToTables("FixedAdj_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void ConfigureMapEntities(
        ModelBuilder model
    )
    {
        model
            .Entity<InstanceRow>()
            .ToTable("MapInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model
            .Entity<NodeRow>()
            .ToTable("MapNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Physical,
        });

        node
            .Property(row => row.Physical)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        OriginalMapping<OriginalA>(model, "MapOriginalA");
        OriginalMapping<OriginalB>(model, "MapOriginalB");
    }

    private static void OriginalMapping<TEntity>(
        ModelBuilder model,
        string table
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(table)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "Physical");
        entity.HasIndex("Graph", "Tenant", "Name");
        entity
            .Property<Guid>("Physical")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<string>("Name")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("From")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("To")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );
}
