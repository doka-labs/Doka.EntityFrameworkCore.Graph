namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stages requested mutation effects as bounded native relations within the actual mutation frame.</summary>
/// <remarks>Publication borrows the frame; it never attaches Host entities or owns the Host transaction.</remarks>
internal sealed class GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey> : GraphRelationalDirectEffects,
    IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly bool _ascendingNullsFirst;
    private readonly GraphMutationBinding<TGraphKey> _binding;
    private readonly List<object?[]> _buffer = new(BatchSize);
    private readonly string[] _directColumns;
    private readonly GraphKeyDescriptor? _edges;
    private readonly GraphKeyDescriptor _nodes;
    private readonly GraphRelationalReadSession _session;
    private readonly GraphRelationalSetTable _table;
    private string _address = null!;
    private bool _disposed;
    private bool _published;

    private GraphRelationalEffectRelation(
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform
    )
    {
        _binding = binding;
        _session = session;
        _ascendingNullsFirst = platform.WorkspaceDialect.AscendingNullsFirst;
        _table = new GraphRelationalSetTable(
            binding.HostBinding,
            binding.GraphInstance,
            session,
            session.Execution,
            platform.WorkspaceDialect);

        _nodes = binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Node
                or GraphSourceKind.HostNode)
            .Key!;

        _edges = binding.Descriptor.IsMultigraph
            ? binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key
            : null;

        List<string> columns =
        [
            "EffectOperation",
            "EffectKind",
            "Kind",
            .. Columns("S"),
            .. Columns("T"),
        ];

        if (_edges is { } edges)
        {
            columns.AddRange(edges.Components.Select((_, index) => "E" + index.ToString(CultureInfo.InvariantCulture)));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _directColumns = columns.ToArray();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var count = _buffer.Count;
        _buffer.Clear();
        var failure = GraphReadCleanup.Release(_session.Execution, count, null);
        failure = await GraphReadCleanup
            .CaptureAsync(_table, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    internal static async ValueTask<GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);
        var result = new GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>(binding, session, platform);

        try
        {
            result._address = await result
                ._table
                .CreateAsync(cancellationToken)
                .ConfigureAwait(false);

            return result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(result, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Records an already verified native change; it does not infer a change from a request.</summary>
    internal Task RecordDirectAsync(
        GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> change,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        change.Edge.EnsureValid();
        var values = new object?[_directColumns.Length];
        values[0] = change.OperationIndex;
        values[1] = change.Kind;
        values[2] = change.Edge.Kind;
        var source = GraphRelationalProjection.Split(_nodes, change.Edge.Source);
        var target = GraphRelationalProjection.Split(_nodes, change.Edge.Target);
        source
            .AsSpan()
            .CopyTo(values.AsSpan(3));

        target
            .AsSpan()
            .CopyTo(values.AsSpan(3 + source.Length));

        if (_edges is { } edges)
        {
            GraphRelationalProjection
                .Split(edges, change.Edge.Key)
                .AsSpan()
                .CopyTo(values.AsSpan(3 + source.Length + target.Length));
        }

        Retain(values);

        return _buffer.Count == BatchSize
            ? FlushAsync(cancellationToken)
            : Task.CompletedTask;
    }

    internal async ValueTask<GraphQueryRelation<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>>
        PublishDirectRelationAsync(
            CancellationToken cancellationToken
        )
    {
        Validate(cancellationToken);
        await PublishAsync(cancellationToken)
            .ConfigureAwait(false);

        var row = Expression.Parameter(typeof(Dictionary<string, object>), "directEffect");
        var edge = Edge(row);
        var output = Expression.New(
            typeof(GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>)
                .GetConstructors()
                .Single(constructor => constructor.GetParameters()
                        .Length
                    == 3),
            Field(row, "EffectOperation"),
            Field(row, "EffectKind"),
            edge);

        return Relation<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>(row, output);
    }

    internal async ValueTask<GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>> PublishDirectAsync(
        Action<CancellationToken> validate,
        GraphEffectLifetime lifetime,
        CancellationToken cancellationToken
    )
    {
        var relation = await PublishDirectRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        return new GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>(relation, validate, lifetime);
    }

    /// <summary>Stores the buffered changes and lends their relation to a statement of the same session.</summary>
    internal async Task<(GraphRelationalSetStorage Storage, string Address)> LendAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        return (_table, _address);
    }

    private GraphQueryRelation<TResult> Relation<TResult>(
        ParameterExpression row,
        Expression output
    ) => GraphQueryRelation.Create(
        _table.Root(_address),
        Expression.Lambda<Func<Dictionary<string, object>, TResult>>(output, row),
        [new GraphQueryOrder(Expression.Lambda(Field(row, "Sequence"), row), false, _ascendingNullsFirst)],
        ascendingNullsFirst: _ascendingNullsFirst);

    private NewExpression Edge(
        Expression row
    )
    {
        var graph = Graph(row);
        var source = GraphSetResultKey.Build(_nodes, "S", row, _table.Metadata);
        var target = GraphSetResultKey.Build(_nodes, "T", row, _table.Metadata);
        var kind = Field(row, "Kind");
        var key = _edges is { } edges
            ? GraphSetResultKey.Build(edges, "E", row, _table.Metadata)
            : Expression.New(
                typeof(SimpleEdgeKey<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                source,
                target,
                kind);

        return Expression.New(
            typeof(EdgeReference<TGraphKey, TNodeKey, TEdgeKey>)
                .GetConstructors()
                .Single(),
            graph,
            key,
            source,
            target,
            kind);
    }

    private Expression Graph(
        Expression row
    ) => GraphSetResultKey.Graph(
        _binding.Graph,
        row,
        _table.Metadata,
        _binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey);

    private Expression Field(
        Expression row,
        string name
    ) => GraphRelationalProjection.Property(row, _table.Metadata.FindProperty(name)!);

    private IEnumerable<string> Columns(
        string prefix
    ) => _nodes.Components.Select((_, index) => prefix + index.ToString(CultureInfo.InvariantCulture));

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private void Retain(
        object?[] values
    )
    {
        _session.Execution.Retain(1);

        try
        {
            _buffer.Add(values);
        }
        catch
        {
            _session.Execution.Release(1);

            throw;
        }
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Validate(_session.Execution, cancellationToken);

        if (_published)
        {
            throw new InvalidOperationException("A native effect relation cannot be republished.");
        }
    }

    private async Task PublishAsync(
        CancellationToken cancellationToken
    )
    {
        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        _published = true;
        _table.Publish();
    }

    private async Task FlushAsync(
        CancellationToken cancellationToken
    )
    {
        if (_buffer.Count == 0)
        {
            return;
        }

        await _table
            .AppendAsync(_address, _directColumns, _buffer, cancellationToken)
            .ConfigureAwait(false);

        _session.Execution.Release(_buffer.Count);
        _buffer.Clear();
    }
}
