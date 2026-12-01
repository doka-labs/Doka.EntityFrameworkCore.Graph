namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

[Collection("Native session cleanup constructor state")]
public sealed partial class GraphSessionCleanupTests
{
    private static int s_invalidConstructorCalls;
    private readonly GraphDatabaseFixture _fixture;

    public GraphSessionCleanupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> CompletionFaults
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static void ConfigureFiltered(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node => node
            .WhereSource(row => row.Enabled)));
    }

    private static void ConfigureStrict(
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
            .Entity<StrictNode>()
            .ToTable("StrictNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<StrictEdge>()
            .ToTable("StrictEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        var key = GraphKey.Components((StrictKey value) => new { value.Value }, parts => new StrictKey(parts.Value));
        model.HasGraph<StrictGraph>(graph =>
        {
            graph
                .HasIdentity("native.strict-principal")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<StrictNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(key, row => new { row.Value })
                .WhereSource(row => row.Enabled));

            graph.Edges<StrictEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(key, row => new { Value = row.From })
                .HasTarget(key, row => new { Value = row.To }));
        });
    }

    /// <summary>A canonical key whose constructor rejects absent native values.</summary>
    public readonly record struct StrictKey
    {
        /// <summary>Creates a valid canonical key.</summary>
        public StrictKey(
            long value
        )
        {
            if (value <= 0)
            {
                Interlocked.Increment(ref s_invalidConstructorCalls);
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            Value = value;
        }

        /// <summary>Gets the canonical native component.</summary>
        public long Value { get; }
    }

    /// <summary>Declares the strict canonical key profile.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictGraph : GraphAccess<long, StrictKey>;

    /// <summary>An existing host node with conditional participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native value.</summary>
        public long Value { get; set; }

        /// <summary>Gets or sets actual graph participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>A physically valid edge whose endpoint can be outside the declared participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StrictEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the physical source component.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the physical target component.</summary>
        public long To { get; set; }
    }
}
