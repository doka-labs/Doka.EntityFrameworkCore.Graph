namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    private static void ConfigureStandalonePrivate(
        ModelBuilder model,
        string mode,
        IGraphProviderModelPolicy policy,
        ITypeMappingSource typeMappingSource
    )
    {
        if (mode is "fixed" or "deep")
        {
            ConfigureFixedStandalone(model, mode);

            return;
        }

        if (mode is "auxiliary")
        {
            ConfigureAuxiliaryStandalone(model);

            return;
        }

        ConfigureRetainedPrivateTables(model, mode);
        ConfigureRetainedPrivateGraph(model, mode);

        if (mode is "host-check")
        {
            ConfigureHostAdoptedChecks(model, policy, typeMappingSource);
        }
    }

    private static void ConfigureFixedStandalone(
        ModelBuilder model,
        string mode
    )
    {
        MappingDefinitions.ConfigureFixed(model);

        if (mode is "deep")
        {
            var row = Expression.Parameter(typeof(FixedNode), "row");
            Expression body = Expression.Constant(true);

            for (var index = 0; index < 80; index++)
            {
                body = Expression.AndAlso(
                    body,
                    Expression.GreaterThanOrEqual(
                        Expression.Property(row, nameof(FixedNode.Id)),
                        Expression.Constant(-(long)index)));
            }

            var predicate = Expression.Lambda<Func<FixedNode, bool>>(body, row);
            model.HasGraph<FixedGraph>(graph => graph.Nodes<FixedNode>(node => node.WhereSource(predicate)));
        }
    }

    private static void ConfigureAuxiliaryStandalone(
        ModelBuilder model
    )
    {
        GraphFeatureOwnerIndexModel.Configure(model, false);
        model
            .Entity<FeatureNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FeatureEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FeatureWindow>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FeatureRule>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FeatureExclusion>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FeatureDuration>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<FeatureGraph>(graph =>
        {
            graph.Nodes<FeatureNode>(node => node.Validity(validity => validity
                .MultipleIntervals()
                .Intervals<FeatureWindow>(window => window.PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RetainedAuxWindowProofs")))));

            graph.Edges<FeatureEdge>(edge => edge
                .Durations(
                    FeatureGraph.Travel,
                    duration => duration.Segments<FeatureDuration>(section => section.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("RetainedAuxDurationProofs"))))
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Recurring<FeatureRule>(rule => rule
                        .PrivateProofs(proof => proof
                            .Version()
                            .Incarnation()
                            .ToTable("RetainedAuxRuleProofs"))
                        .Exceptions<FeatureExclusion>(exception => exception.PrivateProofs(proof => proof
                            .Version()
                            .Incarnation()
                            .ToTable("RetainedAuxExceptionProofs"))))));
        });
    }

    private static void ConfigureRetainedPrivateTables(
        ModelBuilder model,
        string mode
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RetainedPrivateInstance>()
            .ToTable("RetainedPrivateInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Id,
            });

        model
            .Entity<RetainedPrivateInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateNode>()
            .ToTable("RetainedPrivateNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RetainedPrivateNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateEdge>()
            .ToTable("RetainedPrivateEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<RetainedPrivateEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateEdge>()
            .Property(row => row.Code)
            .HasMaxLength(32)
            .IsRequired()
            .HasConversion(
                new ValueConverter<string, string>(
                    value => value.ToUpperInvariant(),
                    value => value.ToLowerInvariant()));

        if (mode is "family")
        {
            model
                .Entity<RetainedOtherInstance>()
                .ToTable("RetainedOtherInstances")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.Tenant,
                    row.Id,
                });

            model
                .Entity<RetainedOtherInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();
        }
    }

    private static void ConfigureRetainedPrivateGraph(
        ModelBuilder model,
        string mode
    )
    {
        var scope = GraphKey.Components(
            (RetainedPrivateScope key) => new
            {
                key.Graph,
                key.Tenant,
            },
            parts => new RetainedPrivateScope(parts.Tenant, parts.Graph));

        var identity = GraphKey.Components(
            (RetainedPrivateOwner key) => new
            {
                key.Kind,
                key.Code,
            },
            parts => new RetainedPrivateOwner(parts.Kind, parts.Code));

        model.HasGraph<RetainedPrivateGraph>(graph =>
        {
            graph
                .HasIdentity("retained-private-storage")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RetainedPrivateInstance>(instance =>
            {
                instance
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.Id,
                            Tenant = 3L,
                        })
                    .WhereSource(row => row.Tenant == 3L);

                ConfigureRetainedInstanceProofs(instance, mode);
            });

            graph.Nodes<RetainedPrivateNode>(node => node
                .HasNodeKey(row => row.Id)
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Graph = row.GraphId,
                        Tenant = 3L,
                    })
                .WhereSource(row => row.Tenant == 3L));

            graph.Edges<RetainedPrivateEdge>(edge =>
            {
                edge
                    .HasEdgeKey(
                        identity,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Code,
                        })
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.GraphId,
                            Tenant = 3L,
                        })
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Tenant == 3L);

                ConfigureRetainedEdgeProofs(edge, mode);
            });

            if (mode is "family")
            {
                graph.Instances<RetainedOtherInstance>(instance => instance
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.Id,
                            Tenant = 4L,
                        })
                    .WhereSource(row => row.Tenant == 4L));
            }

            ConfigureRetainedGlobalProofs(graph, mode);
        });
    }

    private static void ConfigureRetainedInstanceProofs(
        InstanceBuilder<RetainedPrivateInstance> instance,
        string mode
    )
    {
        if (mode is "instance-source")
        {
            instance.PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("RetainedInstanceProofs"));
        }
    }

    private static void ConfigureRetainedEdgeProofs(
        EdgeBuilder<RetainedPrivateEdge> edge,
        string mode
    )
    {
        if (mode is "source" or "both" or "host-check")
        {
            edge.PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("RetainedEdgeProofs"));
        }
    }

    private static void ConfigureRetainedGlobalProofs(
        GraphModelBuilder<RetainedPrivateGraph> graph,
        string mode
    )
    {
        if (mode is "instance" or "both" or "family" or "host-check")
        {
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("RetainedGlobalProofs"));
        }
    }

    private static void ConfigureHostAdoptedChecks(
        ModelBuilder model,
        IGraphProviderModelPolicy policy,
        ITypeMappingSource typeMappingSource
    )
    {
        // WHY: A Host can augment an already Graph-owned table before final capture.
        // Reconciliation accepts that exact owner; its CHECK must survive runtime stripping.
        GraphModelCompiler.Reconcile((IConventionModel)model.Model, [policy], typeMappingSource);
        var name = GraphConstraintReconciler.ProofEntityName("retained-private-storage", null);
        model
            .SharedTypeEntity<Dictionary<string, object>>(name)
            .ToTable(
                "RetainedGlobalProofs",
                table => table.HasCheckConstraint("HostAdoptedPrivate", "`GraphAddress0` >= 0"));

        model
            .Entity<RetainedPrivateEdge>()
            .ToTable(
                "RetainedPrivateEdges",
                table => table.HasCheckConstraint("HostUnrelatedSource", "`Storage` >= 0"));
    }

    private static int StorageDocumentDepth(
        string document
    )
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(document), new JsonReaderOptions { MaxDepth = 1024 });

        var maximum = 0;

        while (reader.Read())
        {
            maximum = Math.Max(maximum, reader.CurrentDepth);
        }

        return maximum;
    }

    /// <summary>Provides an independently selected record for the mixed-v4 omission control.</summary>
    public sealed class SecondCoverageGraph : GraphAccess<long, long>;

    /// <summary>Declares only native-trivial sources and independent private proof storage.</summary>
    public sealed class RetainedPrivateGraph : GraphAccess<RetainedPrivateScope, int, RetainedPrivateOwner>;

    /// <summary>Preserves both canonical graph-domain coordinates.</summary>
    public readonly record struct RetainedPrivateScope(
        long Tenant,
        long Graph
    );

    /// <summary>Preserves a literal owner kind and the actual converted code.</summary>
    public readonly record struct RetainedPrivateOwner(
        byte Kind,
        string Code
    );

    /// <summary>Supplies one actual instance-family branch.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateInstance
    {
        /// <summary>Gets or sets the Host tenant field restricted by source participation.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies a second distinct literal branch of the same canonical graph family.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedOtherInstance
    {
        /// <summary>Gets or sets the Host tenant field restricted by source participation.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies existing scoped endpoint rows without generated values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateNode
    {
        /// <summary>Gets or sets the complete canonical node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the Host tenant field.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies native-trivial physical storage and a literal-bearing public edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateEdge
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public int Storage { get; set; }

        /// <summary>Gets or sets the Host tenant field.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted owner coordinate.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }
    }
}
