namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns initial and final exact native pair relations on the original mutation frame.</summary>
internal sealed class GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphMutationBinding<TGraphKey> _binding;
    private readonly GraphExecutionScope? _queryExecution;
    private readonly GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> _request;
    private readonly GraphRelationalMutationStore _scope;
    private readonly GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> _selection;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _final;
    private bool _finished;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _initial;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldNodes;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldSteps;

    private GraphRelationalMutationDelta(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore scope
    )
    {
        _request = request;
        _binding = binding;
        _scope = scope;
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> all = _ => true;
        _selection = new GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey>(
            new GraphExecutionBinding<TGraphKey>(
                binding.HostBinding,
                binding.Graph,
                request.Options ?? binding.Options),
            GraphSetKind.Connections,
            [],
            request.SourcePredicate ?? all,
            request.SelfPairs is GraphSelfPairs.All,
            request.ExplicitStructural,
            [],
            [],
            [],
            [],
            asOfUtc: request.AsOfUtc,
            cyclicSelfPairs: request.SelfPairs is GraphSelfPairs.Cyclic);

        if (request.Options is not null)
        {
            _queryExecution = scope.Execution.Restrict(_selection.Binding.Options);
        }
    }

    public async ValueTask DisposeAsync()
    {
        var final = _final;
        var initial = _initial;
        _final = null;
        _initial = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(final, null)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(initial, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(_oldSteps, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(_oldNodes, failure)
            .ConfigureAwait(false);

        _oldSteps = null;
        _oldNodes = null;
        GraphReadCleanup.Throw(failure);
    }

    internal static async ValueTask<GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore scope,
        CancellationToken cancellationToken
    )
    {
        var capture = new GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>(request, binding, scope);

        try
        {
            using var query = capture._queryExecution?.Activate();
            if (binding.Options.Algorithms?.MutationComparison?.DeltaCapture
                    is GraphDeltaCaptureStrategy.ReconstructOldView
                && GraphMutationOldView.CanReconstruct(request, capture._selection))
            {
                capture._oldNodes = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: false),
                        scope.ReadPlatform,
                        scope.ReadPlatform.WorkspaceDialect,
                        scope.ReadSession,
                        cancellationToken)
                    .ConfigureAwait(false);

                capture._oldSteps = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: true),
                        scope.ReadPlatform,
                        scope.ReadPlatform.WorkspaceDialect,
                        scope.ReadSession,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                capture._initial = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(
                        capture._selection,
                        scope.ReadPlatform,
                        scope.ReadPlatform.WorkspaceDialect,
                        scope.ReadSession,
                        cancellationToken)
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

    internal async ValueTask<GraphReachabilityDelta<TGraphKey, TNodeKey>> FinishAsync(
        Action<CancellationToken> validate,
        GraphEffectLifetime lifetime,
        CancellationToken cancellationToken,
        bool ended = false
    )
    {
        if (_finished)
        {
            throw new InvalidOperationException("An exact delta captures one initial and one final relation.");
        }

        _scope.Execution.Checkpoint(cancellationToken);
        using var query = _queryExecution?.Activate();

        if (_initial is null
            && _oldNodes is { } nodes
            && _oldSteps is { } steps)
        {
            _initial = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromSnapshotAsync(
                    _selection,
                    _scope.ReadPlatform,
                    _scope.ReadPlatform.WorkspaceDialect,
                    _scope.ReadSession,
                    nodes,
                    steps,
                    cancellationToken)
                .ConfigureAwait(false);

            _oldNodes = null;
            _oldSteps = null;

            // WHY: Completed R0 owns its native result independently. Retiring old facts before R1
            // avoids keeping another complete node/one-hop copy through the effect consumer.
            var cleanup = await GraphReadCleanup
                .CaptureAsync(steps, null)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(nodes, cleanup)
                    .ConfigureAwait(false));
        }

        var initial = _initial ?? throw new InvalidOperationException("The initial native delta view is absent.");
        _finished = true;

        if (!ended)
        {
            _final = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .OpenAsync(
                    _selection,
                    _scope.ReadPlatform,
                    _scope.ReadPlatform.WorkspaceDialect,
                    _scope.ReadSession,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var validateQuery = _queryExecution is null
            ? validate
            : currentCancellationToken =>
            {
                validate(currentCancellationToken);
                _queryExecution.Checkpoint(currentCancellationToken);
            };

        return new GraphReachabilityDelta<TGraphKey, TNodeKey>(
            new GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>>(
                Difference(_final ?? initial, initial, selectedEmpty: ended),
                validateQuery,
                lifetime),
            new GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>>(
                Difference(initial, _final ?? initial, excludedEmpty: ended),
                validateQuery,
                lifetime));
    }

    private GraphQueryRelation<GraphReachabilityChange<TGraphKey, TNodeKey>> Difference(
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> selected,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> excluded,
        bool selectedEmpty = false,
        bool excludedEmpty = false
    )
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "pair");
        var other = Expression.Parameter(typeof(Dictionary<string, object>), "otherPair");
        Expression equal = Expression.Constant(true);

        foreach (var prefix in new[] { "O", "K" })
        {
            for (var index = 0; index < selected.NodeKey.Components.Count; index++)
            {
                var name = prefix + index.ToString(CultureInfo.InvariantCulture);
                equal = Expression.AndAlso(
                    equal,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Property(row, selected.RowMetadata.FindProperty(name)!),
                        GraphRelationalProjection.Property(other, excluded.RowMetadata.FindProperty(name)!)));
            }
        }

        var excludedQuery = excludedEmpty
            ? excluded.Query.Where(_ => false)
            : excluded.Query;

        var match = Expression.Lambda<Func<Dictionary<string, object>, bool>>(equal, other);
        var exists = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [typeof(Dictionary<string, object>)],
            excludedQuery.Expression,
            Expression.Quote(match));

        var graph = GraphSetResultKey.Graph(
            _binding.Graph,
            row,
            selected.RowMetadata,
            _binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
                ?.GraphKey);

        var source = Expression.New(
            typeof(NodeReference<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(),
            graph,
            selected.BuildKey("O", row));

        var target = Expression.New(
            typeof(NodeReference<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(),
            graph,
            selected.BuildKey("K", row));

        var output = Expression.New(
            typeof(GraphReachabilityChange<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(constructor => constructor.GetParameters()
                        .Length
                    == 2),
            source,
            target);

        var selector = Expression.Lambda<Func<Dictionary<string, object>,
            GraphReachabilityChange<TGraphKey, TNodeKey>>>(output, row);

        var baseRelation = selected.CreateRelation(selector);

        if (selectedEmpty)
        {
            // WHY: CreateRelation owns the explicit self-pair policy. Replacing its filtered raw
            // query with selected.Query would report implicit reflexive removals after node retirement.
            baseRelation = baseRelation.WithRaw(
                ((IQueryable<Dictionary<string, object>>)baseRelation.Raw)
                .Where(_ => false));
        }

        var relation = baseRelation.WithRaw(
            ((IQueryable<Dictionary<string, object>>)baseRelation.Raw)
            .Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(Expression.Not(exists), row)));

        if (_request.TargetPredicate is { } predicate)
        {
            var change = Expression.Parameter(typeof(GraphReachabilityChange<TGraphKey, TNodeKey>), "change");
            var body = GraphQueryExpression.Replace(
                predicate.Body,
                predicate.Parameters[0],
                Expression.Property(change, nameof(GraphReachabilityChange<,>.Target)));

            relation = relation.Where(
                Expression.Lambda<Func<GraphReachabilityChange<TGraphKey, TNodeKey>, bool>>(
                    body,
                    change));
        }

        return relation;
    }
}
