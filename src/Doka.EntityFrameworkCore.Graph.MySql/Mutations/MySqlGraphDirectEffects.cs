namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Releasing it runs database I/O (releasing the staged native table), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stages requested direct events in bounded batches with the shared native result domains.</summary>
internal sealed partial class MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey> : IMySqlGraphDirectEffects,
    IMySqlGraphHostChangePublisher, IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private const int InlineLimit = 8;
    private const int EventPage = 256;

    private readonly GraphMutationBinding<TGraphKey> _binding;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly List<object?[]> _buffer = new(InlineLimit);
    private readonly string[] _columns;
    private readonly GraphKeyDescriptor? _edges;
    private readonly GraphKeyDescriptor _nodes;
    private readonly MySqlGraphSetTable _table;
    private string? _address;
    private bool _disposed;
    private Task<string>? _materialization;
    private int _preparing;
    private bool _published;

    private MySqlGraphDirectEffects(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphMutationScope scope,
        MySqlGraphSetTable table
    )
    {
        _binding = binding;
        Scope = scope;
        _table = table;
        _nodes = MySqlGraphWorksetModelPolicy.NodeKey(binding.Descriptor);
        _edges = binding.Descriptor.IsMultigraph
            ? binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key
            : null;

        List<string> columns =
        [
            "EffectOperation",
            "EffectKind",
            "Kind",
            .. _nodes.Components.Select((_, index) => "S" + index.ToString(CultureInfo.InvariantCulture)),
            .. _nodes.Components.Select((_, index) => "T" + index.ToString(CultureInfo.InvariantCulture)),
        ];

        if (_edges is { } edges)
        {
            columns.AddRange(edges.Components.Select((_, index) => "E" + index.ToString(CultureInfo.InvariantCulture)));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _columns = columns.ToArray();
    }

    /// <summary>Exposes only an already published scalar relation for combined reads.</summary>
    internal string? PublishedScalarTable => _published && !_disposed && _address is not null && CanBuffer()
        ? _address
        : null;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseHostRows();
        Scope.Execution.Release(_buffer.Count);
        _buffer.Clear();
        await _table
            .DisposeAsync()
            .ConfigureAwait(false);
    }

    public MySqlGraphMutationScope Scope { get; }

    // WHY: The interface serves every key-type combination; the same combination as this relation is checked
    // once by the type pattern below.
    public async ValueTask RecordAsync<TChangeGraphKey, TChangeNodeKey, TChangeEdgeKey>(
        GraphDirectEdgeChange<TChangeGraphKey, TChangeNodeKey, TChangeEdgeKey> value,
        CancellationToken cancellationToken
    )
        where TChangeGraphKey : notnull
        where TChangeNodeKey : notnull
        where TChangeEdgeKey : notnull
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Scope.Validate(cancellationToken);

        if (_published || value is not GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> change)
        {
            throw new InvalidOperationException("A direct event must retain its actual graph's typed native relation.");
        }

        change.Edge.EnsureValid();
        if (_hostRows is not null)
        {
            await SpillHostRowsAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var values = new object?[_columns.Length];
        values[0] = change.OperationIndex;
        values[1] = change.Kind;
        values[2] = change.Edge.Kind;
        var source = MySqlGraphProjection.Split(_nodes, change.Edge.Source);
        var target = MySqlGraphProjection.Split(_nodes, change.Edge.Target);
        var offset = 3;

        foreach (var component in source)
        {
            values[offset++] = component;
        }

        foreach (var component in target)
        {
            values[offset++] = component;
        }

        if (_edges is { } edges)
        {
            var key = MySqlGraphProjection.Split(edges, change.Edge.Key);

            foreach (var component in key)
            {
                values[offset++] = component;
            }
        }

        Buffer(values);

        if (_buffer.Count == BatchSize)
        {
            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task PublishHostPairsAsync(
        MySqlGraphWriteProtection protection,
        (string Source, string Target)[] pairs,
        GraphDirectEdgeChangeKind kind,
        CancellationToken cancellationToken
    )
    {
        var stored = _binding.Graph.Key is string graph
            && protection.MatchesStoredBatchScope(_binding.HostBinding, graph);

        if (!stored
            && !await MySqlGraphEdgeWriter
                .HostScopeMatchesAsync(_binding, protection, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        if (typeof(TNodeKey) != typeof(string)
            || typeof(TEdgeKey) != typeof(SimpleEdgeKey<string>)
            || _nodes is not { Components.Count: 1, Split: null }
            || _edges is not null)
        {
            throw new InvalidOperationException("A verified Host pair requires scalar text endpoints.");
        }

        _binding.Graph.EnsureValid();
        ObjectDisposedException.ThrowIf(_disposed, this);
        Scope.Validate(cancellationToken);
        if (_published)
        {
            throw new InvalidOperationException("A published relation cannot accept Host pairs.");
        }

        if (_hostRows is not null)
        {
            await SpillHostRowsAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else if (CanKeepHostRows(pairs))
        {
            var operation = MySqlGraphMutationGroup.BeginHostPage(protection.Frame, this, cancellationToken);
            var rows = new HostRows(_binding.Graph, operation, kind, pairs);
            Scope.Execution.Retain(rows.Count);
            _hostRows = rows;

            return;
        }

        for (var index = 0; index < pairs.Length;)
        {
            // WHY: The verified pairs are immutable scalar values. No key codec or Host callback runs
            // while filling a page. Revalidate the actual owner and lease after every awaited flush.
            ObjectDisposedException.ThrowIf(_disposed, this);
            var operation = MySqlGraphMutationGroup.BeginHostPage(protection.Frame, this, cancellationToken);
            Scope.Validate(cancellationToken);

            if (_published)
            {
                throw new InvalidOperationException("A published relation cannot accept Host pairs.");
            }

            var capacity = HostPageCapacity(pairs.AsSpan(index));
            var end = index + Math.Min(capacity - _buffer.Count, pairs.Length - index);

            for (; index < end; index++)
            {
                Scope.Execution.Checkpoint(cancellationToken);
                var pair = pairs[index];
                ArgumentNullException.ThrowIfNull(pair.Source);
                ArgumentNullException.ThrowIfNull(pair.Target);
                Buffer([operation, kind, EdgeKind.Directed, pair.Source, pair.Target]);
            }

            if (_buffer.Count == capacity)
            {
                await FlushAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    public ValueTask<IMySqlGraphHostEdgeBefore?> CaptureHostBeforeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        CancellationToken cancellationToken
    ) => MySqlGraphEdgeWriter.CaptureHostBeforeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        _binding,
        protection,
        before,
        cancellationToken);

    public ValueTask PublishHostChangeAsync(
        MySqlGraphWriteProtection protection,
        IMySqlGraphHostEdgeBefore? before,
        MySqlGraphWriteProtection.ProtectedRow? current,
        CancellationToken cancellationToken
    ) => new(
        MySqlGraphEdgeWriter.PublishHostChangeAsync<TGraphKey, TNodeKey, TEdgeKey>(
            _binding,
            protection,
            before,
            current,
            cancellationToken));

    private int HostPageCapacity(
        ReadOnlySpan<(string Source, string Target)> pairs
    )
    {
        const int limit = MySqlGraphWriteProtection.HostBatch.EndpointLimit;

        // WHY: Only complete pages of verified scalar additions can widen. Never mix operations,
        // alter a budgeted buffer, or leave an oversized tail for the ordinary event writer.
        if (_buffer.Count != 0
            || pairs.Length < limit
            || Scope.Execution.RemainingRetainedRecords is not null)
        {
            return BatchSize;
        }

        for (var index = 1; index < limit; index++)
        {
            if (pairs[index].Source != pairs[0].Source)
            {
                return BatchSize;
            }
        }

        return limit;
    }

    // WHY: Native result rows carry heterogeneous mapped CLR values.
    private void Buffer(
        object?[] values
    )
    {
        Scope.Execution.Retain(1);

        try
        {
            _buffer.Add(values);
        }
        catch
        {
            Scope.Execution.Release(1);

            throw;
        }
    }

    internal static async ValueTask<MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken,
        bool allowBuffer = false
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(scope, binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var capture = new MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            scope,
            new MySqlGraphSetTable(session, binding.GraphInstance));

        try
        {
            if (!allowBuffer
                || !capture.CanBuffer())
            {
                capture._address = await capture
                    ._table
                    .CreateAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            return capture;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(capture, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    internal async ValueTask<GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>> PublishAsync(
        Action<CancellationToken> validate,
        GraphEffectLifetime lifetime,
        bool requiresCombinedTable,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Scope.Validate(cancellationToken);

        if (!_published
            && _address is null
            && (_hostRows is null || !requiresCombinedTable)
            && _buffer.Count <= InlineLimit)
        {
            _published = true;
            _table.Publish();
            return new GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>(
                Describe(_table.PendingRoot()),
                validate,
                lifetime,
                _hostRows is null
                    ? CopyRows()
                    : _hostRows,
                readCancellationToken => PrepareAsync(lifetime, readCancellationToken));
        }

        var relation = await PublishRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        return new GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>(relation, validate, lifetime);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal async ValueTask<GraphQueryRelation<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>>
        PublishRelationAsync(
            CancellationToken cancellationToken
        )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_published)
        {
            throw new InvalidOperationException("A requested direct relation may be published only once.");
        }

        var address = await MaterializeAsync(cancellationToken)
            .ConfigureAwait(false);

        _published = true;
        _table.Publish();

        return Describe(_table.Root(address));
    }

    private GraphQueryRelation<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>> Describe(
        IQueryable<Dictionary<string, object>> root
    )
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "directEffect");
        var graph = MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.BuildGraphReference(
            _binding.Graph,
            row,
            _table.Metadata,
            MySqlGraphWorksetModelPolicy.GraphKey(_binding.Descriptor));

        var source = MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.BuildResultKey(
            _nodes,
            "S",
            row,
            _table.Metadata);

        var target = MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.BuildResultKey(
            _nodes,
            "T",
            row,
            _table.Metadata);

        var kind = MySqlGraphProjection.Property(row, _table.Metadata.FindProperty("Kind")!);
        var edgeKey = _edges is { } edges
            ? MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.BuildResultKey(edges, "E", row, _table.Metadata)
            : Expression.New(
                typeof(SimpleEdgeKey<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                source,
                target,
                kind);

        var edge = Expression.New(
            typeof(EdgeReference<TGraphKey, TNodeKey, TEdgeKey>)
                .GetConstructors()
                .Single(),
            graph,
            edgeKey,
            source,
            target,
            kind);

        var output = Expression.New(
            typeof(GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>)
                .GetConstructors()
                .Single(constructor => constructor.GetParameters()
                        .Length
                    == 3),
            MySqlGraphProjection.Property(row, _table.Metadata.FindProperty("EffectOperation")!),
            MySqlGraphProjection.Property(row, _table.Metadata.FindProperty("EffectKind")!),
            edge);

        var selector =
            Expression.Lambda<Func<Dictionary<string, object>, GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>>(
                output,
                row);

        var order = Expression.Lambda(
            MySqlGraphProjection.Property(row, _table.Metadata.FindProperty("Sequence")!),
            row);

        var relation = GraphQueryRelation.Create(root, selector, [new GraphQueryOrder(order, false)]);

        return relation;
    }

    private async Task FlushAsync(
        CancellationToken cancellationToken
    )
    {
        if (_buffer.Count == 0)
        {
            return;
        }

        _address ??= await _table
            .CreateAsync(cancellationToken)
            .ConfigureAwait(false);

        await _table
            .AppendAsync(_address, _columns, _buffer, cancellationToken)
            .ConfigureAwait(false);

        Scope.Execution.Release(_buffer.Count);
        _buffer.Clear();
    }
}
