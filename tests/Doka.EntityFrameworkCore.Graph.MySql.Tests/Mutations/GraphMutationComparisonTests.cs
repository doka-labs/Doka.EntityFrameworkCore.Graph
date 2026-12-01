namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks productive direct/staged bulk input and old-view reconstruction on joint native targets.</summary>
public sealed partial class GraphMutationComparisonTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphMutationComparisonTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets both immutable input strategies and ordinary versus asynchronous finite sources.</summary>
    public static TheoryData<string, bool, bool> Inputs
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, false, false);
                data.Add(target.Alias, false, true);
                data.Add(target.Alias, true, false);
                data.Add(target.Alias, true, true);
            }

            return data;
        }
    }

    /// <summary>Gets every finite input form with plain or explicitly mapped data.</summary>
    public static TheoryData<string, int, bool, bool> OrdinaryInputs
    {
        get
        {
            var data = new TheoryData<string, int, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false, false);
                    data.Add(target.Alias, source, false, true);
                    data.Add(target.Alias, source, true, false);
                    data.Add(target.Alias, source, true, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets native targets and both complete beginning-view representations.</summary>
    public static TheoryData<string, bool> DeltaCases
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> rows,
        [EnumeratorCancellation] CancellationToken operationCancellationToken
    )
    {
        // WHY: Check cancellation before yielding each row from the supplied read-only list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            operationCancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;

            yield return rows[index];
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<ComparisonEdge>()
            .ToTable("BulkComparisonEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Token)
            .HasMaxLength(64)
            .HasDefaultValue("stored-token");

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(64)
            .HasDefaultValue("default")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Amount)
            .HasDefaultValue(0L);

        model.HasGraph<ComparisonGraph>(graph =>
        {
            graph
                .HasIdentity("native.mutation-comparison")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .WhereSource(row => row.Enabled)
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ComparisonEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });

        var key = GraphKey.Components(
            (BatchKey value) => new
            {
                value.Id,
                value.Token,
            },
            parts => new BatchKey(parts.Id, parts.Token));

        model.HasGraph<CompoundComparisonGraph>(graph =>
        {
            graph
                .HasIdentity("native.compound-mutation-comparison")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ComparisonEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(
                    key,
                    row => new
                    {
                        row.Id,
                        row.Token,
                    })
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .HasData(
                    CompoundComparisonGraph.Data,
                    data => data
                        .Map(value => value.Payload, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });
    }

    /// <summary>Declares a separate generated-edge comparison graph without changing Host entity inheritance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ComparisonGraph : GraphAccess<long, long, long>;

    /// <summary>Declares a generated compound logical identity on the same unchanged Host entity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompoundComparisonGraph : GraphAccess<long, long, BatchKey>
    {
        internal static GraphData<BatchData> Data { get; } = new("native.compound-batch-data");
    }

    /// <summary>Retains both actual generated/produced logical identity components.</summary>
    /// <param name="Id">The native generated numeric component.</param>
    /// <param name="Token">The actual stored server-default component.</param>
    public readonly record struct BatchKey(
        long Id,
        string Token
    );

    /// <summary>Supplies explicitly mapped generated-edge data independently of correlation.</summary>
    /// <param name="Payload">The explicit stored payload.</param>
    /// <param name="Amount">The explicit numeric value.</param>
    public sealed record BatchData(
        string Payload,
        long Amount
    );

    /// <summary>Represents one independently generated authoritative edge.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ComparisonEdge
    {
        /// <summary>Gets or sets the native generated original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long Target { get; set; }

        /// <summary>Gets or sets the actual server-default logical identity component.</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>Gets or sets the explicitly supplied or native-default payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets or sets the explicitly supplied or native-default amount.</summary>
        public long Amount { get; set; }
    }
}
