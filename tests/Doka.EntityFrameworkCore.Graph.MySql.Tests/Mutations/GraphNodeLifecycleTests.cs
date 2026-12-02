namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies actual participation, Host callbacks and instance lifecycle against native rows.</summary>
public sealed partial class GraphNodeLifecycleTests
{
    private static readonly GraphData<NodeValues> s_data = new("lifecycle.node");
    private static readonly GraphData<NodePatch> s_patch = new("lifecycle.patch");
    private static readonly GraphData<bool> s_enabled = new("lifecycle.enabled");
    private readonly GraphDatabaseFixture _fixture;

    public GraphNodeLifecycleTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets ordinary and retained compact-adjacency execution profiles.</summary>
    public static TheoryData<string, bool> Layouts => GraphHostProofSaveTests.Compositions;

    /// <summary>Gets bounded low and high degrees for native command-growth verification.</summary>
    public static TheoryData<string, int> Degrees
    {
        get
        {
            var data = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 8);
                data.Add(target.Alias, 64);
            }

            return data;
        }
    }

    private static void Configure(
        ModelBuilder model,
        bool hostPopulation,
        bool adjacency
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeGraphInstance>()
            .Property<bool>("Alive")
            .HasDefaultValue(true);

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

        model.HasGraph<LifecycleGraph>(graph =>
        {
            graph
                .HasIdentity("node.lifecycle")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance
                .HasGraphKey(row => row.Id)
                .WhereSource(row => EF.Property<bool>(row, "Alive"))
                .GraphOwned());

            if (hostPopulation)
            {
                graph.HostNodes<NativeNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));
            }
            else
            {
                graph.Nodes<NativeNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled)
                    .HasData(s_data, data => data.Map(value => value.Payload, row => row.Payload))
                    .HasData(s_patch, data => data.MapOptional(value => value.Payload, row => row.Payload))
                    .HasData(s_enabled, data => data.Map(value => value, row => row.Enabled)));
            }

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            if (adjacency)
            {
                graph.Adjacency(storage => storage
                    .ToTables("Life_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            }
        });
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`,`Payload`)
            VALUES (101,7,1,0,1,'one'),(102,7,2,0,1,'two'),(103,7,3,0,1,'three')
            """,
            cancellationToken);
    }

    private static Task<int> SeedEdgesAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`)
        VALUES (7,1,2,0,1),(7,3,1,0,1),(7,2,3,0,1)
        """,
        cancellationToken);

    private sealed class NodeValues
    {
        public NodeValues(
            string? payload
        )
        {
            Payload = payload;
        }

        public string? Payload { get; }
    }

    private sealed record NodePatch(GraphValue<string?> Payload);

    /// <summary>Declares explicit participation and graph-owned instance lifecycle for native controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LifecycleGraph : GraphAccess<long, long>;

    /// <summary>Declares a constant source context with no separately owned lifecycle authority.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedGraph : GraphAccess<long, long>;

    /// <summary>Declares node participation without selecting any original-edge source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeOnlyGraph : GraphAccess<long, long>;

    private sealed class FailIncidentDelete : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FailIncidentDelete(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int ActualEffects { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal))
            {
                ActualEffects++;

                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
