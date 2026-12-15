namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSharedSourceAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesHostStorageId = ["HostStorageId"];
    private static readonly string[] s_namesNodesAlphaNodesBeta = ["NodesAlpha", "NodesBeta"];
    private static readonly string[] s_namesWindowsAlphaWindowsBeta = ["WindowsAlpha", "WindowsBeta"];

    /// <summary>Exercises named instance, node and edge roots through the real provider model conventions.</summary>
    private static void ConfigureMain(
        ModelBuilder model,
        bool hostNodes
    )
    {
        MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
        MapShared<BasicNode>(model, "NamedNodes", row => row.StorageId);
        MapShared<BasicEdge>(model, "NamedEdges", row => row.StorageId);
        model.HasGraph<BasicGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));

            if (hostNodes)
            {
                graph.HostNodes<BasicNode>("NamedNodes", ConfigureNode);
            }
            else
            {
                graph.Nodes<BasicNode>("NamedNodes", ConfigureNode);
            }

            graph.Edges<BasicEdge>(
                "NamedEdges",
                edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureNode(
        NodeBuilder<BasicNode> node
    ) => node
        .HasGraphKey(row => row.GraphId)
        .HasNodeKey(row => row.Id)
        .HasEntity(row => row);

    /// <summary>Repeats one named source after adding another root of the same CLR type.</summary>
    private static void ConfigureDualNodes(
        ModelBuilder model
    )
    {
        MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
        MapShared<BasicNode>(model, "NodesAlpha", row => row.StorageId);
        MapShared<BasicNode>(model, "NodesBeta", row => row.StorageId);
        model.HasGraph<BasicGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<BasicNode>(
                "NodesAlpha",
                node =>
                {
                    ConfigureNode(node);
                    node.WhereSource(row => row.IsActive);
                });

            graph.Nodes<BasicNode>(
                "NodesBeta",
                node =>
                {
                    ConfigureNode(node);
                    node.WhereSource(row => row.TenantId == 7);
                });
        });

        model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>("NodesAlpha", ConfigureNode));
    }

    /// <summary>Selects nested sources by actual EF name with independent invalid-name controls.</summary>
    private static void ConfigureTemporal(
        ModelBuilder model,
        string? missingFeature = null
    )
    {
        MapTemporalTables(model);
        model.HasGraph<RouteGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RouteScope>("TemporalScopes", instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<RouteNode>(
                "TemporalNodes",
                node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

            graph.Edges<RouteEdge>(
                "TemporalEdges",
                edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<EdgeWindow>(
                            SelectedName("WindowsAlpha", "interval", missingFeature),
                            window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                        .Intervals<EdgeWindow>(
                            "WindowsBeta",
                            window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                        .Recurring<PeriodicRow>(
                            SelectedName("NamedRules", "recurrence", missingFeature),
                            rule => rule
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasRuleKey(row => row.Id)
                                .OnClearDeleteRow()
                                .Read(row => new GraphRecurrence.UtcPeriodic(
                                    new GraphTimeWindow(row.FirstFromUtc, row.FirstUntilUtc),
                                    row.Period,
                                    new GraphRecurrenceBounds(row.Count, row.UntilUtc, null)))
                                .Exceptions<RuleExclusion>(
                                    SelectedName("NamedExceptions", "exception", missingFeature),
                                    window => window
                                        .HasGraphKey(row => row.GraphId)
                                        .HasRuleKey(row => row.RuleId)
                                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))))
                    .Durations(
                        RouteGraph.Profile,
                        duration => duration.Segments<DurationRow>(
                            SelectedName("NamedSegments", "segment", missingFeature),
                            segment => segment
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.BaseDuration))));
        });
    }

    private static void MapTemporalTables(
        ModelBuilder model
    )
    {
        MapShared<RouteScope>(model, "TemporalScopes", row => row.Id);
        MapShared<RouteNode>(
            model,
            "TemporalNodes",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<RouteEdge>(
            model,
            "TemporalEdges",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<EdgeWindow>(model, "WindowsAlpha", row => row.StorageId);
        MapShared<EdgeWindow>(model, "WindowsBeta", row => row.StorageId);
        MapShared<PeriodicRow>(
            model,
            "NamedRules",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<RuleExclusion>(model, "NamedExceptions", row => row.StorageId);
        MapShared<DurationRow>(model, "NamedSegments", row => row.StorageId);
    }

    private static string SelectedName(
        string name,
        string feature,
        string? missingFeature
    ) => feature == missingFeature
        ? "Missing-" + feature
        : name;

    private static void MapShared<TEntity>(
        ModelBuilder model,
        string name,
        Expression<Func<TEntity, object?>> key
    )
        where TEntity : class => model
        .SharedTypeEntity<TEntity>(name)
        .ToTable(name)
        .UseStorageEngine("InnoDB")
        .HasKey(key);

    public sealed class SharedParticipation
    {
        public long StorageId { get; init; }
        public Guid GraphId { get; init; }
        public long Id { get; init; }
        public long HostStorageId { get; init; }
        public BasicNode Host { get; init; } = null!;
    }

    public sealed class SharedProjection
    {
        public long Id { get; set; }
    }
}
