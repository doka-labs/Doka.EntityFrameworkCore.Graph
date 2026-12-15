namespace Doka.EntityFrameworkCore.Graph.Tests;

public static partial class MappingDefinitions
{
    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    public static void ConfigureComponentOwners(
        ModelBuilder model
    )
    {
        ConfigureScim(model);
        ConfigureComponentOwnerTables(model);

        var scope = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        var key = GraphKey.Components(
            (ResourceKey value) => new
            {
                value.Kind,
                value.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<ComponentOwnerGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<SourceScope>(instance => instance.HasGraphKey(
                scope,
                row => new
                {
                    row.TenantId,
                    row.SourceId,
                }));

            graph.Nodes<ResourceRow>(node => node
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.LocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ComponentWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasNodeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                    .Recurring<ComponentRule>(rule => rule
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasNodeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasRuleKey(
                            key,
                            row => new
                            {
                                Kind = row.RuleKind,
                                LocalId = row.RuleLocalId,
                            })
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null))))));

            graph.Edges<MembershipRow>(edge => edge
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasEdgeKey(
                    key,
                    row => new
                    {
                        Kind = row.MemberKind,
                        LocalId = row.MemberLocalId,
                    })
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = row.MemberKind,
                        LocalId = row.MemberLocalId,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = row.GroupKind,
                        LocalId = row.GroupLocalId,
                    })
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ComponentWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                    .Recurring<ComponentRule>(rule => rule
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasRuleKey(
                            key,
                            row => new
                            {
                                Kind = row.RuleKind,
                                LocalId = row.RuleLocalId,
                            })
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<ComponentExclusion>(exception => exception
                            .GraphOwnedRows()
                            .HasGraphKey(
                                scope,
                                row => new
                                {
                                    row.TenantId,
                                    row.SourceId,
                                })
                            .HasRuleKey(
                                key,
                                row => new
                                {
                                    row.Kind,
                                    row.LocalId,
                                })
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc))))
                .Durations(
                    new GraphDurations("component-profile"),
                    duration => duration.Segments<ComponentDuration>(section => section
                        .GraphOwnedRows()
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.TenantId,
                                row.SourceId,
                            })
                        .HasEdgeKey(
                            key,
                            row => new
                            {
                                row.Kind,
                                row.LocalId,
                            })
                        .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                        .HasKind(row => row.SectionKind)
                        .HasBaseDuration(row => row.BaseDuration)
                        .HasLinearOrigin(row => row.OriginUtc)
                        .HasLinearRate(row => row.ChangeTicks, row => row.ElapsedTicks))));
        });
    }

    private static void ConfigureComponentOwnerTables(
        ModelBuilder model
    )
    {
        model
            .Entity<ComponentWindow>()
            .ToTable("ComponentWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentRule>()
            .ToTable("ComponentRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentExclusion>()
            .ToTable("ComponentExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentDuration>()
            .ToTable("ComponentDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ComponentDuration>()
            .Property(row => row.SectionKind)
            .HasConversion<byte>();
    }
}
