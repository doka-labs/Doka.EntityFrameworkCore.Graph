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
    private readonly GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? _changes;
    private readonly GraphExecutionScope? _queryExecution;
    private readonly GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> _request;
    private readonly GraphRelationalMutationStore _scope;
    private readonly GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> _selection;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _final;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _finalSteps;
    private bool _finished;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _initial;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldNodes;
    private GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldSteps;

    private GraphRelationalMutationDelta(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore scope,
        GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? changes = null
    )
    {
        _changes = changes;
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

        failure = await GraphReadCleanup
            .CaptureAsync(_finalSteps, failure)
            .ConfigureAwait(false);

        _finalSteps = null;
        _oldNodes = null;
        _oldSteps = null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Prepares a group that consists of one save, whose verified edge changes replace the old view.</summary>
    /// <returns>Whether the store proved that no other write can change an edge of the graph.</returns>
    internal static async ValueTask<bool> TryPrepareSavedAsync(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore scope,
        CancellationToken cancellationToken
    )
    {
        var capture = new GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey>(request, binding, scope);

        return GraphMutationOldView.CanRestrictOrigins(request, capture._selection, scope.Execution)
            && capture._selection.IsUnfilteredStatic
            && GraphRelationalFactLayout.CoversSavedPaths(binding.Descriptor)
            && await scope
                .TryProtectSavedChangesAsync(cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Opens the delta of a prepared save without reading the graph.</summary>
    internal static GraphRelationalMutationDelta<TGraphKey, TNodeKey, TEdgeKey> OpenSaved(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationStore scope,
        GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey> changes
    ) => new(request, binding, scope, changes);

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
            if (GraphMutationOldView.CanRestrictOrigins(request, capture._selection, scope.Execution))
            {
                capture._oldSteps = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: true),
                        scope.ReadPlatform,
                        scope.ReadPlatform.WorkspaceDialect,
                        scope.ReadSession,
                        cancellationToken,
                        GraphPairSnapshot.Initial,
                        scope is GraphRelationalDbMutationStore database
                            ? database.BeforeSource
                            : null)
                    .ConfigureAwait(false);
            }
            else if (binding.Options.Algorithms?.MutationComparison?.DeltaCapture is GraphDeltaCaptureStrategy
                    .ReconstructOldView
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        if (_changes is { } saved)
        {
            var (storage, address) = await saved
                .LendAsync(cancellationToken)
                .ConfigureAwait(false);

            _initial = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromSavedAsync(
                    _selection,
                    _scope.ReadPlatform,
                    _scope.ReadPlatform.WorkspaceDialect,
                    _scope.ReadSession,
                    storage,
                    address,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_oldSteps is { } original
            && _oldNodes is null)
        {
            if (!ended)
            {
                _finalSteps = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .OpenAsync(
                        GraphMutationOldView.Facts(_selection, steps: true),
                        _scope.ReadPlatform,
                        _scope.ReadPlatform.WorkspaceDialect,
                        _scope.ReadSession,
                        cancellationToken,
                        GraphPairSnapshot.Final)
                    .ConfigureAwait(false);
            }

            _initial = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromSnapshotAsync(
                    _selection,
                    _scope.ReadPlatform,
                    _scope.ReadPlatform.WorkspaceDialect,
                    _scope.ReadSession,
                    original,
                    original,
                    cancellationToken,
                    _finalSteps)
                .ConfigureAwait(false);

            if (!_initial.IsPairedDelta
                && _finalSteps is { } current)
            {
                _final = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .FromSnapshotAsync(
                        _selection,
                        _scope.ReadPlatform,
                        _scope.ReadPlatform.WorkspaceDialect,
                        _scope.ReadSession,
                        original,
                        current,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: Both independent pair relations have finished reading the one-hop facts.
            var finalCleanup = await GraphReadCleanup
                .CaptureAsync(_finalSteps, null)
                .ConfigureAwait(false);

            _finalSteps = null;
            _oldSteps = null;
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(original, finalCleanup)
                    .ConfigureAwait(false));
        }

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

        if (!ended
            && _final is null
            && !initial.IsPairedDelta)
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

        return CreateDelta(initial, validate, lifetime, ended);
    }

    /// <summary>Exposes the added and removed pairs between the initial and the final relation.</summary>
    private GraphReachabilityDelta<TGraphKey, TNodeKey> CreateDelta(
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> initial,
        Action<CancellationToken> validate,
        GraphEffectLifetime lifetime,
        bool ended
    )
    {
        var validateQuery = _queryExecution is null
            ? validate
            : currentCancellationToken =>
            {
                validate(currentCancellationToken);
                _queryExecution.Checkpoint(currentCancellationToken);
            };

        return new GraphReachabilityDelta<TGraphKey, TNodeKey>(
            new GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>>(
                Difference(_final ?? initial, initial, added: true, ended),
                validateQuery,
                lifetime),
            new GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>>(
                Difference(initial, _final ?? initial, added: false, ended),
                validateQuery,
                lifetime));
    }

    private GraphQueryRelation<GraphReachabilityChange<TGraphKey, TNodeKey>> Difference(
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> selected,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> excluded,
        bool added,
        bool ended
    )
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "pair");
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

        var selector =
            Expression.Lambda<Func<Dictionary<string, object>, GraphReachabilityChange<TGraphKey, TNodeKey>>>(
                output,
                row);

        var kind = added
            ? GraphDirectEdgeChangeKind.Added
            : GraphDirectEdgeChangeKind.Removed;

        var input = selected switch
        {
            { IsPairedDelta: true } => selected.Query.Where(pair
                => EF.Property<GraphDirectEdgeChangeKind>(pair, "EffectKind") == kind),
            _ when ended && added => selected.Query.Where(_ => false),
            _ when ended => selected.Query,
            _ => selected.ExceptPairs(excluded),
        };

        var relation = selected.CreateRelation(selector, input: input);

        if (_request.TargetPredicate is { } predicate)
        {
            var change = Expression.Parameter(typeof(GraphReachabilityChange<TGraphKey, TNodeKey>), "change");
            var body = GraphQueryExpression.Replace(
                predicate.Body,
                predicate.Parameters[0],
                Expression.Property(change, nameof(GraphReachabilityChange<,>.Target)));

            relation = relation.Where(
                Expression.Lambda<Func<GraphReachabilityChange<TGraphKey, TNodeKey>, bool>>(body, change));
        }

        return relation;
    }
}
