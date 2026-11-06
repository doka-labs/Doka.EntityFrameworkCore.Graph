namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the actual composite Unicode schema between offline and native owner-index controls.</summary>
internal static class GraphFeatureOwnerIndexModel
{
    internal static void Configure(
        ModelBuilder model,
        bool scoped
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

        model
            .Entity<FeatureDuration>()
            .Property(row => row.Duration)
            .HasConversion(value => value.Ticks, value => TimeSpan.FromTicks(value));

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
}

/// <summary>Identifies a complete composite graph domain.</summary>
public readonly record struct FeatureScope(
    long Tenant,
    long Graph
);

/// <summary>Retains typed node and named-edge identities.</summary>
public sealed class FeatureGraph : GraphAccess<FeatureScope, string, string>
{
    /// <summary>Names the selected piecewise duration profile.</summary>
    public static GraphDurations Travel { get; } = new("travel");
}

/// <summary>Stores the complete Host graph address.</summary>
public sealed class FeatureInstance
{
    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }
}

/// <summary>Stores a node whose public identity may recur in another graph.</summary>
public sealed class FeatureNode
{
    /// <summary>Gets or sets the actual physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical identity.</summary>
    public string Id { get; set; } = string.Empty;
}

/// <summary>Stores a named edge with independently scoped identity.</summary>
public sealed class FeatureEdge
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the named edge identity.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the source.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>Gets or sets the target.</summary>
    public string To { get; set; } = string.Empty;
}

/// <summary>Stores one node-owned time window.</summary>
public sealed class FeatureWindow
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical node owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}

/// <summary>Stores a recurrence whose owner supplies an optional graph scope.</summary>
public sealed class FeatureRule
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the named edge owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical recurrence identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the first inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the first exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}

/// <summary>Stores a window belonging to an actual recurrence.</summary>
public sealed class FeatureExclusion
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical recurrence owner.</summary>
    public long Rule { get; set; }

    /// <summary>Gets or sets the inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}

/// <summary>Stores one named-edge duration section.</summary>
public sealed class FeatureDuration
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical named edge owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the inclusive section start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive section end.</summary>
    public DateTime UntilUtc { get; set; }

    /// <summary>Gets or sets the duration profile kind.</summary>
    public GraphDurationSectionKind Kind { get; set; }

    /// <summary>Gets or sets the nonnegative duration.</summary>
    public TimeSpan Duration { get; set; }
}
