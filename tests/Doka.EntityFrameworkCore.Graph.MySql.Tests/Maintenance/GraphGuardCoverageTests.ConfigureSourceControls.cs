namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    private static void ConfigureSourceControls(
        ModelBuilder model,
        SourceScopeCodec? codec,
        bool includeAuxiliary = false,
        bool physicalPointIdentity = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var instances = model
            .Entity<SourceControlInstance>()
            .ToTable("SourceControlInstances")
            .UseStorageEngine("InnoDB");

        instances.HasKey(row => row.Id);
        instances
            .Property(row => row.Id)
            .HasMaxLength(32)
            .IsRequired()
            .ValueGeneratedNever();

        var nodes = ConfigureSourceControlNodes(model, physicalPointIdentity);
        var edges = model
            .Entity<SourceControlEdge>()
            .ToTable("SourceControlEdges")
            .UseStorageEngine("InnoDB");

        edges.HasKey(row => new
        {
            row.Tenant,
            row.Id,
        });

        edges
            .Property(row => row.Tenant)
            .HasMaxLength(32)
            .IsRequired();

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (includeAuxiliary)
        {
            var windows = ConfigureSourceControlWindows(model);

            // WHY: The window converter must capture the codec in the same closure as the other scope converters;
            // native qualification compares the converter expressions of all canonical coordinates.
            if (codec is not null)
            {
                windows
                    .Property(row => row.Tenant)
                    .HasConversion(new ValueConverter<string, string>(value => codec.Encode(value), value => value));
            }
        }

        if (codec is not null)
        {
            var converter = new ValueConverter<string, string>(value => codec.Encode(value), value => value);
            instances
                .Property(row => row.Id)
                .HasConversion(converter);

            nodes
                .Property(row => row.Tenant)
                .HasConversion(converter);

            edges
                .Property(row => row.Tenant)
                .HasConversion(converter);
        }

        model.HasGraph<SourceControlGraph>(graph => ConfigureSourceControlGraph(graph, includeAuxiliary));
    }

    private static EntityTypeBuilder<SourceControlNode> ConfigureSourceControlNodes(
        ModelBuilder model,
        bool physicalPointIdentity
    )
    {
        var nodes = model
            .Entity<SourceControlNode>()
            .ToTable("SourceControlNodes")
            .UseStorageEngine("InnoDB");

        nodes.HasKey(row => new
        {
            row.Tenant,
            row.Id,
        });

        nodes
            .Property(row => row.Tenant)
            .HasMaxLength(32)
            .IsRequired();

        nodes
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (physicalPointIdentity)
        {
            nodes
                .Property<long>("Partition")
                .ValueGeneratedNever();

            nodes.HasKey("Partition", nameof(SourceControlNode.Id));
            nodes
                .Property(row => row.Tenant)
                .IsRequired();
        }

        return nodes;
    }

    private static EntityTypeBuilder<SourceControlWindow> ConfigureSourceControlWindows(
        ModelBuilder model
    )
    {
        var windows = model
            .Entity<SourceControlWindow>()
            .ToTable("SourceControlWindows")
            .UseStorageEngine("InnoDB");

        windows.HasKey(row => new
        {
            row.Tenant,
            row.StorageId,
        });

        windows
            .Property(row => row.Tenant)
            .HasMaxLength(32)
            .IsRequired();

        windows
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        return windows;
    }

    private static void ConfigureSourceControlGraph(
        GraphModelBuilder<SourceControlGraph> graph,
        bool includeAuxiliary
    )
    {
        graph
            .IsDirected()
            .IsMultigraph();

        graph.Instances<SourceControlInstance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<SourceControlNode>(source => source
            .HasGraphKey(row => row.Tenant)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.Edges<SourceControlEdge>(source =>
        {
            source
                .HasGraphKey(row => row.Tenant)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasEdgeKey(row => row.Id);

            if (includeAuxiliary)
            {
                source.Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<SourceControlWindow>(window => window
                        .HasGraphKey(row => row.Tenant)
                        .HasEdgeKey(row => row.Edge)
                        .HasWindow(row => row.Start, row => row.End)));
            }
        });
    }

    private static IQueryable<int[]> AliasClaimQuery(
        NativeContext context
    )
    {
        var request = context
            .Graph<AliasGraph>()
            .InGraph(7L)
            .CreateRequest(GraphStructuralOperation.ContainsNode, "first", null!, false);

        var identity = new MySqlGraphIdentityResolution<long, string, Guid>(request);
        var source = request.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var root = identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "original");
        var from = identity.Endpoint(source.SourceKey!, row);
        var to = identity.Endpoint(source.TargetKey!, row);

        return MySqlGraphSourceQuery.Select<int[]>(
            root,
            Expression.Lambda(Expression.NewArrayInit(typeof(int), from.Claims, to.Claims), row));
    }

    private static async Task<(bool Valid, GraphValidationAreas Areas, GraphValidationCode[] Codes)>
        ValidateOriginalClaimsAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        return (report.IsValid, report.ValidatedAreas, report
            .Findings
            .Select(finding => finding.Code)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
    }

    private static void ConfigureOriginalClaims(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureLiteralStorage(model);

        if (mode is "named" or "alias" or "disjoint")
        {
            model.HasGraph<NamedOriginalClaimGraph>(graph => ConfigureOriginalClaims(graph, mode));
        }
        else
        {
            model.HasGraph<SimpleOriginalClaimGraph>(graph => ConfigureOriginalClaims(graph, mode));
        }
    }

    private static void ConfigureOriginalClaims<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string mode
    )
        where TGraph : GraphAccess
    {
        graph
            .IsMixed()
            .AllowSelfEdges();

        var named = typeof(TGraph) == typeof(NamedOriginalClaimGraph);

        if (named)
        {
            graph.IsMultigraph();
        }

        graph.Instances<MaintenanceFixture.Instance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<MaintenanceFixture.Node>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.Edges<MaintenanceFixture.Original>(ConfigureSource);

        if (mode is "alias")
        {
            // WHY: The explicitly selected EF name creates a distinct graph source declaration
            // over the same actual metadata and PK; a copied second row would be a real conflict.
            graph.Edges<MaintenanceFixture.Original>(typeof(MaintenanceFixture.Original).FullName!, ConfigureSource);
        }

        void ConfigureSource(
            EdgeBuilder<MaintenanceFixture.Original> source
        )
        {
            source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind, "D", "U")
                .WhereSource(row => row.Enabled);

            if (named)
            {
                // WHY: An existing required Host column supplies the logical key independently
                // of StorageId. The native CI collation must identify 'first' and 'FIRST'.
                source.HasEdgeKey(row => row.From);
            }
        }
    }

    private static void ConfigureFootprint(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureFootprintTables(model);

        if (mode is "clock")
        {
            model
                .Entity<FootprintNode>()
                .HasQueryFilter(row => DateTime.UtcNow > DateTime.UnixEpoch);
        }

        if (mode is "dependency-clock")
        {
            model
                .Entity<FootprintRule>()
                .HasQueryFilter(row => DateTime.UtcNow > DateTime.UnixEpoch);
        }

        model.HasGraph<FootprintGraph>(graph => ConfigureFootprintGraph(graph, mode));
    }

    private static void ConfigureFootprintTables(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<GraphHostDomainProtectionTests.Owner>()
            .ToTable("FootOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GraphHostDomainProtectionTests.Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintNode>()
            .ToTable("FootNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintRule>()
            .ToTable("FootRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintRule>()
            .HasOne<FootprintNode>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => row.NodeId);

        model
            .Entity<FootprintTag>()
            .ToTable("FootTags")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FootprintTag>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FootprintNode>()
            .HasMany(row => row.Tags)
            .WithMany()
            .UsingEntity<FootprintLink>(
                right => right
                    .HasOne<FootprintTag>()
                    .WithMany()
                    .HasForeignKey(row => row.TagId),
                left => left
                    .HasOne<FootprintNode>()
                    .WithMany()
                    .HasForeignKey(row => row.NodeId),
                link =>
                {
                    link
                        .ToTable("FootLinks")
                        .UseStorageEngine("InnoDB");

                    link.HasKey(row => new
                    {
                        row.DomainId,
                        row.NodeId,
                        row.TagId,
                    });
                });
    }

    private static void ConfigureFootprintGraph(
        GraphModelBuilder<FootprintGraph> graph,
        string mode
    )
    {
        graph.IsDirected();
        graph.Instances<GraphHostDomainProtectionTests.Owner>(source => source
            .HasGraphKey(row => row.Id)
            .HasVersion(row => row.Revision)
            .HasIncarnation(row => row.Incarnation));

        graph.HostNodes<FootprintNode>(source =>
        {
            source
                .HasGraphKey(row => row.DomainId)
                .HasNodeKey(row => row.Id);

            if (mode is "covered-skip" or "missing-skip-join")
            {
                source.WhereSource(row => row.Tags.Any(tag => tag.Enabled));
            }
            else if (mode is "union")
            {
                source.WhereSource(row => row.Rules.Any(rule => rule.Enabled) && row.Tags.Any(tag => tag.Enabled));
            }
            else
            {
                source.WhereSource(row => row.Rules.Any(rule => rule.Enabled));
            }
        });

        graph.HasHostReadProof<long>(
            "source-footprint",
            proof =>
            {
                proof
                    .FromInstance<GraphHostDomainProtectionTests.Owner>()
                    .HostNodes<FootprintNode>();

                if (mode is "covered-nav" or "clock" or "dependency-clock" or "union")
                {
                    proof.Dependency<FootprintRule>(row => row.DomainId);
                }

                if (mode is "covered-skip" or "missing-skip-join")
                {
                    proof.Dependency<FootprintTag>(row => row.DomainId);
                }

                if (mode is "covered-skip")
                {
                    proof.Dependency<FootprintLink>(row => row.DomainId);
                }
            });

        if (mode is "union")
        {
            graph.HasHostReadProof<long>(
                "second-source-footprint",
                proof => proof
                    .FromInstance<GraphHostDomainProtectionTests.Owner>()
                    .HostNodes<FootprintNode>()
                    .Dependency<FootprintTag>(row => row.DomainId)
                    .Dependency<FootprintLink>(row => row.DomainId));
        }
    }
}
