namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies extended mutations against independent authoritative native rows.</summary>
public sealed partial class GraphExtendedEdgeMutationTests
{
    private static readonly string[] s_expectedStringFirstSecond = ["first", "second"];

    private static readonly GraphData<Values> s_data = new("extended.data");
    private readonly GraphDatabaseFixture _fixture;

    public GraphExtendedEdgeMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<ExtendedEdge>()
            .ToTable("ExtendedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue("fallback")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Amount)
            .HasDefaultValue(0L);

        model
            .Entity<ExtendedEdge>()
            .Property(row => row.Token)
            .HasMaxLength(36)
            .HasDefaultValueSql("(uuid())");

        model.HasGraph<ExtendedGraph>(graph =>
        {
            graph
                .HasIdentity("extended.edge.operations")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasData(
                    s_data,
                    data => data
                        .Map(value => value.Text, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });

        model.HasGraph<FilteredGraph>(graph =>
        {
            graph
                .HasIdentity("extended.filtered.data")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .WhereSource(row => row.Amount >= 0)
                .HasData(
                    s_data,
                    data => data
                        .Map(value => value.Text, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });

        model.HasGraph<DefaultKeyGraph>(graph =>
        {
            graph
                .HasIdentity("extended.default.key")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Token)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    /// <summary>Supplies the selected mapped creation/update values.</summary>
    /// <param name="Text">The explicitly supplied nullable payload.</param>
    /// <param name="Amount">The explicitly supplied amount.</param>
    public sealed record Values(
        string? Text,
        long Amount
    );

    /// <summary>Defines a multigraph with a native identity key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ExtendedGraph : GraphAccess<long, long, long>;

    /// <summary>Defines explicit typed data that controls ordinary edge participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FilteredGraph : GraphAccess<long, long, long>;

    /// <summary>Defines a multigraph with a native server-default logical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DefaultKeyGraph : GraphAccess<long, long, string>;

    private sealed class FailingInput : IAsyncEnumerable<EdgeInput<long>>,
        IAsyncEnumerator<EdgeInput<long>>
    {
        private readonly Exception _cleanup;
        private readonly Exception _primary;

        private bool _read;

        public FailingInput(
            Exception primary,
            Exception cleanup
        )
        {
            _primary = primary;
            _cleanup = cleanup;
        }

        internal bool Disposed { get; private set; }

        public IAsyncEnumerator<EdgeInput<long>> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => this;

        public EdgeInput<long> Current => new(1L, 2L);

        public ValueTask<bool> MoveNextAsync()
        {
            if (_read)
            {
                return ValueTask.FromException<bool>(_primary);
            }

            _read = true;

            return ValueTask.FromResult(true);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            return ValueTask.FromException(_cleanup);
        }
    }

    /// <summary>Represents the authoritative native original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ExtendedEdge : INativeHostEntity
    {
        /// <summary>Observes unintended Host construction.</summary>
        public ExtendedEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated native edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph-instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the nullable payload.</summary>
        public string? Payload { get; set; }

        /// <summary>Gets or sets the server-default logical key.</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>Gets or sets the native amount.</summary>
        public long Amount { get; set; }
    }
}
