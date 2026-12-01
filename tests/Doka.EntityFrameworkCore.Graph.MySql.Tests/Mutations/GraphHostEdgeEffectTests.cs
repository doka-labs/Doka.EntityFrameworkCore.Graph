namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies requested original-edge changes made by the selected actual Host-save child.</summary>
public sealed partial class GraphHostEdgeEffectTests
{
    private static readonly GraphData<string?> s_payload = new("host.direct.payload");
    private static readonly GraphData<bool> s_enabled = new("host.direct.enabled");
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _testOutput;

    public GraphHostEdgeEffectTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper testOutput
    )
    {
        _fixture = fixture;
        _testOutput = testOutput;
    }

    /// <summary>Gets both retained-storage and no-index native profiles.</summary>
    public static TheoryData<string, bool> Layouts => GraphNodeLifecycleTests.Layouts;

    /// <summary>Gets exact no-op, mapped payload and unselected Host-business changes.</summary>
    public static TheoryData<string, bool, int> DataCases
    {
        get
        {
            var result = new TheoryData<string, bool, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                for (var layout = 0; layout < 2; layout++)
                {
                    for (var mode = 0; mode < 3; mode++)
                    {
                        result.Add(target.Alias, layout != 0, mode);
                    }
                }
            }

            return result;
        }
    }

    private static GraphEffectSet<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>> DirectEdges(
        GraphMutationEffects<long, long, SimpleEdgeKey<long>> effects
    ) => effects.DirectEdges ?? throw new InvalidOperationException("The requested direct effect set is missing.");

    private static async Task SeedEdgeAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = 'before'", cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        bool adjacency,
        bool mapEnabled = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeNode>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeNode>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeEdge>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model.HasGraph<HostEffectGraph>(graph =>
        {
            graph
                .HasIdentity("host.edge.direct.events")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .HasData(s_payload, data => data.Value(row => row.Payload));

                if (mapEnabled)
                {
                    edge.HasData(s_enabled, data => data.Value(row => row.Enabled));
                }
            });

            if (adjacency)
            {
                graph.Adjacency(storage => storage
                    .ToTables("DirectHost_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            }
        });
    }

    /// <summary>Defines direct effects over actual Host lifecycle callbacks.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class HostEffectGraph : GraphAccess<long, long>;
}
