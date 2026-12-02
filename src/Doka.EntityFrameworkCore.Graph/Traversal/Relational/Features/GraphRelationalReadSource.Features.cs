namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    private GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>? _features;
    private GraphRelationalTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>? _temporal;

    /// <summary>Gets only SQL roots published by this live source's temporal admission owner.</summary>
    internal IReadOnlySet<Expression>? TemporalRoots => _temporal?.KnownRoots;

    /// <summary>Creates selected-feature IO only after this operation has qualified its native session.</summary>
    internal GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> Features(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = GetInitializedSession(execution, cancellationToken);

        return _features ??= new GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>(
            Request,
            this,
            session);
    }

    /// <summary>Opens selected edge facts through the structural cursor's actual charged original page.</summary>
    private async ValueTask<IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>> OpenFeatureEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> roles,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await InitializeAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        var cursor = _prefetch?.Take(canonicalNode, direction)
                as GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
            ?? new GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>(this, session, canonicalNode, direction);

        cursor.SelectFeatures(roles);

        return cursor;
    }

    /// <summary>Publishes explicit AsOf admission; ordinary structural reads allocate no temporal owner.</summary>
    private async Task InitializeTemporalAsync(
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        if (Request.AsOfUtc is null
            || _temporal is not null)
        {
            return;
        }

        var temporal = await GraphRelationalTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>
            .OpenAsync(
                Request,
                this,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        _temporal = temporal;
        Identity.UseTemporalAdmission(temporal.Predicate);
    }

    /// <summary>Retires temporary temporal relations before their borrowed native read view is released.</summary>
    private async Task DisposeFeaturesAsync()
    {
        var temporal = _temporal;
        _temporal = null;
        _features = null;

        if (temporal is not null)
        {
            await temporal
                .DisposeAsync()
                .ConfigureAwait(false);
        }
    }
}
