namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the actual composite Unicode schema between offline and native owner-index controls.</summary>
internal static class GraphFeatureOwnerIndexModel
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    internal static void Configure(
        ModelBuilder model,
        bool scoped
    )
    {
        ConfigureFeatureHostTables(model);
        ConfigureFeatureOwnerTables(model);

        model
            .Entity<FeatureDuration>()
            .Property(row => row.Duration)
            .HasConversion(value => value.Ticks, value => TimeSpan.FromTicks(value));

        UseMicrosecondDateTimeColumns(model);

        if (!scoped)
        {
            foreach (var type in new[]
                {
                    typeof(FeatureWindow), typeof(FeatureRule), typeof(FeatureExclusion), typeof(FeatureDuration),
                })
            {
                model
                    .Entity(type)
                    .Ignore("Tenant")
                    .Ignore("Graph");
            }
        }

        var scope = GraphKey.Components(
            (FeatureScope key) => new
            {
                key.Tenant,
                key.Graph,
            },
            parts => new FeatureScope(parts.Tenant, parts.Graph));

        model.HasGraph<FeatureGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<FeatureInstance>(row => row.HasGraphKey(
                scope,
                value => new
                {
                    value.Tenant,
                    value.Graph,
                }));

            graph.Nodes<FeatureNode>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    })
                .HasNodeKey(value => value.Id)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<FeatureWindow>(window =>
                    {
                        window
                            .HasNodeKey(value => value.Owner)
                            .HasWindow(value => value.FromUtc, value => value.UntilUtc);

                        if (scoped)
                        {
                            window.HasGraphKey(
                                scope,
                                value => new
                                {
                                    value.Tenant,
                                    value.Graph,
                                });
                        }
                    })));

            graph.Edges<FeatureEdge>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    })
                .HasEdgeKey(value => value.Id)
                .HasSource(value => value.From)
                .HasTarget(value => value.To)
                .Durations(
                    FeatureGraph.Travel,
                    duration => duration.Segments<FeatureDuration>(section =>
                    {
                        section
                            .HasEdgeKey(value => value.Owner)
                            .HasWindow(value => value.FromUtc, value => value.UntilUtc)
                            .HasKind(value => value.Kind)
                            .HasBaseDuration(value => value.Duration);

                        if (scoped)
                        {
                            section.HasGraphKey(
                                scope,
                                value => new
                                {
                                    value.Tenant,
                                    value.Graph,
                                });
                        }
                    }))
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Recurring<FeatureRule>(rule =>
                    {
                        rule
                            .HasEdgeKey(value => value.Owner)
                            .HasRuleKey(value => value.Id)
                            .OnClearDeleteRow()
                            .Read(value => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(value.FromUtc, value.UntilUtc),
                                TimeSpan.FromDays(1),
                                new GraphRecurrenceBounds(1, null, null)))
                            .Exceptions<FeatureExclusion>(exception =>
                            {
                                exception
                                    .HasRuleKey(value => value.Rule)
                                    .HasWindow(value => value.FromUtc, value => value.UntilUtc);

                                if (scoped)
                                {
                                    exception.HasGraphKey(
                                        scope,
                                        value => new
                                        {
                                            value.Tenant,
                                            value.Graph,
                                        });
                                }
                            });

                        if (scoped)
                        {
                            rule.HasGraphKey(
                                scope,
                                value => new
                                {
                                    value.Tenant,
                                    value.Graph,
                                });
                        }
                    })));
        });
    }

    private static void ConfigureFeatureHostTables(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FeatureInstance>()
            .ToTable("FeatureInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        model
            .Entity<FeatureNode>()
            .ToTable("FeatureNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureNode>()
            .Property(row => row.Id)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureEdge>()
            .ToTable("FeatureEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureEdge>()
            .Property(row => row.Id)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureEdge>()
            .Property(row => row.From)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureEdge>()
            .Property(row => row.To)
            .HasMaxLength(32)
            .IsRequired();
    }

    private static void ConfigureFeatureOwnerTables(
        ModelBuilder model
    )
    {
        model
            .Entity<FeatureWindow>()
            .ToTable("FeatureWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureWindow>()
            .Property(row => row.Owner)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureRule>()
            .ToTable("FeatureRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureRule>()
            .Property(row => row.Owner)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureExclusion>()
            .ToTable("FeatureExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureDuration>()
            .ToTable("FeatureDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FeatureDuration>()
            .Property(row => row.Owner)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<FeatureDuration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();
    }

    private static void UseMicrosecondDateTimeColumns(
        ModelBuilder model
    )
    {
        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTime))
                {
                    property.SetColumnType("datetime(6)");
                }
            }
        }
    }
}
