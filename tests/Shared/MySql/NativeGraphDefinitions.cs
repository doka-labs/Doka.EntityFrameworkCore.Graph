namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Maps genuine host tables before selecting their public graph roles.</summary>
internal static class NativeGraphDefinitions
{
    internal static void ConfigureScalar(
        ModelBuilder model
    )
    {
        ConfigureScalarHost(model);
        model.HasGraph<NativeDirectedGraph>(graph =>
        {
            graph
                .HasIdentity("native.directed")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    /// <summary>Maps scalar Host entities once before a caller declares its own graph semantics.</summary>
    internal static void ConfigureScalarHost(
        ModelBuilder model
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
            .Entity<NativeNode>()
            .ToTable("NativeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeNode>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);

        model
            .Entity<NativeEdge>()
            .ToTable("NativeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);
    }

    internal static void ConfigureComposite(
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
            .HasMaxLength(64)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<NativeCompositeEdge>()
            .ToTable("CompositeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.FromLocal)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.ToLocal)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_bin");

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
                .HasIdentity("native.composite")
                .IsDirected();

            graph.Instances<NativeCompositeInstance>(instance => instance
                .HasGraphKey(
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
                        Kind = row.ToKind,
                        Local = row.ToLocal,
                    }));
        });
    }

    internal static void ConfigureInstalledComposite(
        ModelBuilder model
    )
    {
        ConfigureComposite(model);
        model.HasGraph<NativeCompositeGraph>(graph => graph.UseInstalledWorksets("NativeWork"));
    }

    internal static void ConfigureConverted(
        ModelBuilder model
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
            .Entity<NativeConvertedNode>()
            .ToTable("ConvertedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeConvertedNode>()
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<NativeConvertedEdge>()
            .ToTable("ConvertedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeConvertedEdge>()
            .Property(row => row.From)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<NativeConvertedEdge>()
            .Property(row => row.To)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<NativeConvertedGraph>(graph =>
        {
            graph
                .HasIdentity("native.converted")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeConvertedNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeConvertedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    internal static void ConfigureJoined(
        ModelBuilder model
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
            .Entity<NativeJoinedNode>()
            .ToTable("JoinedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeJoinedNode>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<NativeJoinedEdge>()
            .ToTable("JoinedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeJoinedEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<NativeJoinedEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<NativeJoinedGraph>(graph =>
        {
            graph
                .HasIdentity("native.joined")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeJoinedNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.PublicId));

            graph.Edges<NativeJoinedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSourceReference(row => row.Source)
                .HasTargetReference(row => row.Target));
        });
    }

    internal static void ConfigureShared(
        ModelBuilder model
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

        foreach (var name in new[] { "SelectedNodes", "UnselectedNodes" })
        {
            var root = model.SharedTypeEntity<NativeNode>(name);
            root
                .ToTable(name)
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            root
                .Property(row => row.Id)
                .ValueGeneratedNever();

            root
                .Property(row => row.Payload)
                .HasMaxLength(1024);
        }

        model
            .Entity<NativeEdge>()
            .ToTable("NativeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);

        model.HasGraph<NativeDirectedGraph>(graph =>
        {
            graph
                .HasIdentity("native.shared")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(
                "SelectedNodes",
                node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    internal static void ConfigureHostNodes(
        ModelBuilder model
    )
    {
        ConfigureScalar(model);
        model.HasGraph<NativeHostGraph>(graph =>
        {
            graph
                .HasIdentity("native.host-nodes")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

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
