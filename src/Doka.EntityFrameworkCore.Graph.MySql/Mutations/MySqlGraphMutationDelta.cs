namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns initial and final exact native pair relations on the original mutation frame.</summary>
internal sealed partial class MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphMutationBinding<TGraphKey> _binding;
    private readonly MySqlGraphWriteProtection _protection;
    private readonly GraphExecutionScope? _queryExecution;
    private readonly GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> _request;
    private readonly MySqlGraphMutationScope _scope;
    private readonly GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> _selection;
    private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _final;
    private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _finalSteps;
    private bool _finished;
    private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _initial;
    private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldNodes;
    private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _oldSteps;

    private MySqlGraphMutationDelta(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphMutationScope scope,
        MySqlGraphWriteProtection protection
    )
    {
        _request = request;
        _binding = binding;
        _scope = scope;
        _protection = protection;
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

    internal string? PublishedJournalTable { get; private set; }

    // WHY: When one direction is proved empty, only the other can require a database
    // read. Keep both directions and direct effects together for a mixed server result.
    internal bool RequiresCombinedTable => PublishedJournalTable is not null
        && _initial is { NoAdditions: false, NoRemovals: false };

    private bool CanReadPairs => typeof(TGraphKey) == typeof(string)
        && typeof(TNodeKey) == typeof(string)
        && _request.SelfPairs is GraphSelfPairs.Cyclic
        && _request.Options is null
        && _request.TargetPredicate is null
        && MySqlGraphWorksetModelPolicy.GraphKey(_binding.Descriptor) is { } graph
        && MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>.IsVariableText(graph)
        && MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>.IsVariableText(
            MySqlGraphWorksetModelPolicy.NodeKey(_binding.Descriptor));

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

        if ((_scope.Journal ?? _scope.SavedChanges) is { } journal)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(journal, failure)
                .ConfigureAwait(false);
        }

        _finalSteps = null;
        _oldNodes = null;
        _oldSteps = null;
        GraphReadCleanup.Throw(failure);
    }

    internal static async ValueTask<MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request,
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphMutationScope scope,
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var capture = new MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey>(request, binding, scope, protection);

        // WHY: The old view follows from the final edges and the verified changes of the save.
        if (scope.SavedChanges is not null)
        {
            return capture;
        }

        try
        {
            using var query = capture._queryExecution?.Activate();
            if (scope.Journal is { } journal)
            {
                await journal
                    .StartAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (GraphMutationOldView.CanRestrictOrigins(request, capture._selection, scope.Execution))
            {
                capture._oldSteps = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: true),
                        scope,
                        protection,
                        cancellationToken,
                        snapshotPairs: GraphPairSnapshot.Initial)
                    .ConfigureAwait(false);
            }
            else if (binding.Options.Algorithms?.MutationComparison?.DeltaCapture is GraphDeltaCaptureStrategy
                    .ReconstructOldView
                && GraphMutationOldView.CanReconstruct(request, capture._selection))
            {
                capture._oldNodes = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: false),
                        scope,
                        protection,
                        cancellationToken)
                    .ConfigureAwait(false);

                capture._oldSteps = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(
                        GraphMutationOldView.Facts(capture._selection, steps: true),
                        scope,
                        protection,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                capture._initial = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(capture._selection, scope, protection, cancellationToken)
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
        CancellationToken cancellationToken
    )
    {
        if (_finished)
        {
            throw new InvalidOperationException("An exact delta captures one initial and one final relation.");
        }

        _scope.Validate(cancellationToken);
        using var query = _queryExecution?.Activate();

        if ((_scope.Journal ?? _scope.SavedChanges) is { } journal)
        {
            journal.Validate(_scope);
            var inline = CanReadPairs;
            _initial = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromJournalAsync(_selection, _scope, journal, inline, cancellationToken)
                .ConfigureAwait(false);

            if (inline)
            {
                PublishedJournalTable = _initial.SplitJournalTable;
            }

            await journal
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else if (_oldSteps is { } original
            && _oldNodes is null)
        {
            if (_scope.Ended is null)
            {
                _finalSteps = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(
                        GraphMutationOldView.Facts(_selection, steps: true),
                        _scope,
                        _protection,
                        cancellationToken,
                        snapshotPairs: GraphPairSnapshot.Final)
                    .ConfigureAwait(false);
            }

            _initial = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromSnapshotAsync(
                    _selection,
                    _scope,
                    original,
                    original,
                    cancellationToken,
                    _finalSteps,
                    inline: CanReadPairs)
                .ConfigureAwait(false);

            if (!_initial.IsPairedDelta
                && _finalSteps is { } current)
            {
                _final = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .FromSnapshotAsync(_selection, _scope, original, current, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: All result owners have finished reading the one-hop facts.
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
            _initial = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .FromSnapshotAsync(_selection, _scope, nodes, steps, cancellationToken)
                .ConfigureAwait(false);

            _oldNodes = null;
            _oldSteps = null;

            // WHY: Published R0 no longer reads the old fact relations. Release those copies before
            // final evaluation instead of extending their lifetime through the Host consumer.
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

        // WHY: The paired result has one cleanup owner even though both public views read it.
        var final = initial;
        if (!initial.IsPairedDelta)
        {
            _final ??= _scope.Ended is { } ended
                ? await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureEmptyAsync(_selection, _scope, _protection, ended, cancellationToken)
                    .ConfigureAwait(false)
                : await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                    .CaptureAsync(_selection, _scope, _protection, cancellationToken)
                    .ConfigureAwait(false);

            final = _final;
        }

        return CreateDelta(initial, final, validate, lifetime);
    }

    /// <summary>Exposes the added and removed pairs between the two captured relations.</summary>
    private GraphReachabilityDelta<TGraphKey, TNodeKey> CreateDelta(
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> initial,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> final,
        Action<CancellationToken> validate,
        GraphEffectLifetime lifetime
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
                Difference(final, initial, added: true),
                validateQuery,
                lifetime,
                Pairs(final, GraphDirectEdgeChangeKind.Added)),
            new GraphEffectSet<GraphReachabilityChange<TGraphKey, TNodeKey>>(
                Difference(initial, final, added: false),
                validateQuery,
                lifetime,
                Pairs(initial, GraphDirectEdgeChangeKind.Removed)));
    }
}
