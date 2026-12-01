namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds shared set production to actual MySql identity, protection and transport owners.</summary>
internal sealed partial class MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
    : GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly List<MySqlGraphWriterSourceQuery.BoundRoot> _currentRoots = [];
    private readonly IdentityAdapter _identity;
    private readonly MySqlGraphSession _session;
    private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    private MySqlGraphSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session
    )
        : base(request, new MySqlGraphSetTable(session, request.Binding.GraphInstance))
    {
        _source = source;
        _session = session;
        _identity = new IdentityAdapter(source.Identity);
    }

    private MySqlGraphSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) : base(request, null)
    {
        _source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        _session = null!;
        _identity = new IdentityAdapter(_source.Identity);
    }

    private MySqlGraphSetTable Tables => (MySqlGraphSetTable)Storage;

    internal IReadOnlySet<Expression>? TemporalRoots => _source.TemporalRoots;
    protected override GraphExecutionScope Execution => _session.Execution;
    protected override GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey> Identity => _identity;
    protected override IReadOnlyList<GraphSourceDescriptor> EdgeSources => _source.EdgeSources;

    /// <summary>Builds the same projection/order description without opening a native read owner.</summary>
    internal static GraphQueryRelation<TResult> Describe<TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request).Result<TResult>();

    protected override ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.InspectNodeAsync(key, execution, cancellationToken);

    protected override Expression NativeValue(
        Expression value,
        RelationalTypeMapping mapping
    ) => MySqlGraphBinaryProjection.Wrap(value, mapping);

    protected override Expression DifferentClaim(
        GraphSourceDescriptor source,
        Expression row
    ) => MySqlGraphOriginalIdentity.DifferentClaim(Request.Binding.Descriptor, source, row, _source.Identity.Root);

    protected override Expression EqualEndpoint(
        GraphKeyDescriptor first,
        Expression firstRow,
        GraphKeyDescriptor second,
        Expression secondRow
    ) => MySqlGraphOriginalIdentity.EqualEndpoint(
        Request.Binding.Descriptor,
        first,
        firstRow,
        second,
        secondRow,
        _source.Identity.Root);

    protected override (Expression Directed, Expression Undirected) Kinds(
        GraphSourceDescriptor source,
        Expression row
    ) => MySqlGraphOriginalIdentity.Kinds(Request.Binding.Descriptor, source, row);

    /// <summary>Reconstructs complete canonical result coordinates using the shared constructor expansion.</summary>
    internal static Expression BuildResultKey(
        GraphKeyDescriptor key,
        string prefix,
        Expression row,
        IEntityType metadata
    ) => GraphSetResultKey.Build(
        key,
        prefix,
        row,
        metadata,
        static (value, property) => MySqlGraphBinaryProjection.Wrap(value, property.GetRelationalTypeMapping()));

    /// <summary>Retains bound provenance and the native binary projection of graph-instance coordinates.</summary>
    internal static Expression BuildGraphReference(
        GraphReference<TGraphKey> graph,
        Expression row,
        IEntityType metadata,
        GraphKeyDescriptor? key
    ) => GraphSetResultKey.Graph(
        graph,
        row,
        metadata,
        key,
        static (value, property) => MySqlGraphBinaryProjection.Wrap(value, property.GetRelationalTypeMapping()));

    protected override async ValueTask DisposeSourceAsync()
    {
        var failure = await GraphReadCleanup
            .CaptureAsync(_source, null)
            .ConfigureAwait(false);

        for (var index = _currentRoots.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_currentRoots[index], failure);
        }

        _currentRoots.Clear();
        GraphReadCleanup.Throw(failure);
    }
}
