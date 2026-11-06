namespace Doka.Graph;

/// <summary>Coordinates all journey terminals, one execution scope and independent timed output ownership.</summary>
internal sealed class GraphJourneyTraversal<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphQueryOptions? _defaults;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphQueryOptions? _hardLimits;
    private readonly GraphJourneyReduction _reductions;
    private readonly IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TimeProvider? _timeProvider;

    /// <summary>Binds the qualified source without starting a clock or allocating temporal source records.</summary>
    internal GraphJourneyTraversal(
        IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphJourneyReduction reductions = GraphJourneyReduction.All,
        GraphJourneyDiagnostics? diagnostics = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(source.Rules);
        ArgumentNullException.ThrowIfNull(source.NodeComparer);
        ArgumentNullException.ThrowIfNull(source.EdgeComparer);
        defaults?.Validate();
        hardLimits?.Validate();

        if ((reductions & ~GraphJourneyReduction.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(reductions));
        }

        _source = source;
        _defaults = defaults;
        _hardLimits = hardLimits;
        _timeProvider = timeProvider;
        _reductions = reductions;
        _diagnostics = diagnostics;
    }

    /// <summary>Completes exactly the requested temporal proof, or propagates its actual failure.</summary>
    internal async ValueTask<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
        TNodeKey start,
        TNodeKey target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                start,
                target,
                request,
                direction,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>(request.Objective, result.Exists, result.Journey);
    }

    /// <summary>Permits an owned optional budget stop with only a complete valid incumbent.</summary>
    internal async ValueTask<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreAsync(
        TNodeKey start,
        TNodeKey target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                start,
                target,
                request,
                direction,
                options,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        var proof = result.StopReason is GraphStopReason.Completed
            ? new GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>(request.Objective, result.Exists, result.Journey)
            : null;

        return new GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>(proof, result.StopReason, result.Journey);
    }

    private async ValueTask<RunResult> RunAsync(
        TNodeKey start,
        TNodeKey target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        bool exploratory,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);

        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        var execution = new GraphExecutionScope(
            GraphQueryOptions.Resolve(options, _defaults, _hardLimits),
            _timeProvider,
            _diagnostics?.Observations,
            cancellationToken);

        var diagnostics = _diagnostics;
        var result = new RunResult();
        var output = new OutputOwner(_source.Graph, request, execution);
        GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>? search = null;
        Exception? failure = null;

        try
        {
            var source = await InspectAsync(start, execution, cancellationToken)
                .ConfigureAwait(false);

            var destination = await InspectAsync(target, execution, cancellationToken)
                .ConfigureAwait(false);

            if (source.Inspection.IsAdmitted
                && destination.Inspection.IsAdmitted)
            {
                var same = _source.NodeComparer.Equals(
                    source.Inspection.CanonicalKey,
                    destination.Inspection.CanonicalKey);

                var arrivalFits = request.LatestArrivalUtc is not { } deadline || deadline >= request.ReferenceTimeUtc;

                if (same
                    && arrivalFits
                    && await UsableAsync(
                            source.Availability,
                            request.ReferenceTimeUtc.Ticks,
                            execution,
                            result,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    result.Exists = true;

                    if (request.Objective is not GraphJourneyObjective.Existence)
                    {
                        output.Zero(source.Inspection.CanonicalKey);
                    }
                }
                else if (arrivalFits
                    && (request.LatestFirstDepartureUtc is not { } latest || latest >= request.ReferenceTimeUtc))
                {
                    search = new GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>(
                        _source,
                        destination.Inspection.CanonicalKey,
                        request,
                        direction,
                        execution,
                        _reductions,
                        diagnostics);

                    output.Bind(search.State);
                    var winner = await search
                        .RunAsync(
                            source,
                            exploratory && request.Objective is not GraphJourneyObjective.Existence
                                ? output.Prepare
                                : null,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (winner >= 0)
                    {
                        result.Exists = true;

                        if (request.Objective is not GraphJourneyObjective.Existence)
                        {
                            output.Prepare(winner);
                        }
                    }
                }
            }

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(search, failure)
            .ConfigureAwait(false);

        result.CleanupFailed |= search?.CleanupFailed ?? false;

        if (failure is null)
        {
            try
            {
                execution.Checkpoint(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        // WHY: An identical-looking error from another scope or any cleanup is not this query's optional stop.
        var partial = exploratory
            && !result.CleanupFailed
            && failure is GraphBudgetExceededException budget
            && execution.IsEligibleBudgetStop(budget);

        if (partial)
        {
            result.StopReason = ((GraphBudgetExceededException)failure!).StopReason;
        }

        failure = output.Close(failure is null || partial, failure);
        partial &= !output.CleanupFailed;

        if (diagnostics is not null)
        {
            diagnostics.Snapshot = execution.Observations?.Capture();
        }

        if (failure is not null
            && !partial)
        {
            GraphReadCleanup.Throw(failure);
        }

        result.Journey = output.Candidate;

        return result;
    }

    private async ValueTask<GraphJourneyNodeFacts<TNodeKey>> InspectAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        var node = await _source
            .InspectJourneyNodeAsync(key, execution, cancellationToken)
            .ConfigureAwait(false);

        execution.Checkpoint(cancellationToken);

        if (!node.Inspection.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        return node;
    }

    private static async ValueTask<bool> UsableAsync(
        IGraphJourneyAvailabilitySource? source,
        long instant,
        GraphExecutionScope execution,
        RunResult result,
        CancellationToken cancellationToken
    )
    {
        if (source is null
            || source.IsUnbounded)
        {
            return true;
        }

        execution.Retain(1, GraphRetainedRole.SourceCursor);
        IGraphJourneyAvailabilityCursor? cursor = null;
        GraphJourneyWindowBatch? batch = null;
        Exception? failure = null;
        var usable = false;
        var candidate = false;
        var demand = new GraphTickRange(instant, instant + 1);

        try
        {
            execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            cursor = await source
                .OpenAsync(demand, execution, cancellationToken)
                .ConfigureAwait(false);

            var previous = cursor.Coverage;
            previous.ValidateProgress(demand, null, false);

            while (!usable)
            {
                execution.Checkpoint(cancellationToken);
                execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
                batch = await cursor
                    .ReadAsync(128, cancellationToken)
                    .ConfigureAwait(false);

                execution.Observations?.RecordWork(
                    batch is null
                        ? GraphObservationMetric.AvailabilitySourceEofs
                        : GraphObservationMetric.AvailabilityRowsReturned,
                    batch?.Count ?? 1);

                var coverage = cursor.Coverage;
                coverage.ValidateProgress(demand, previous, batch is null);
                previous = coverage;

                if (batch is not null)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        execution.Checkpoint(cancellationToken);
                        execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
                        candidate |= batch[index]
                            .Contains(instant);
                    }

                    batch.Dispose();
                    batch = null;
                }

                // WHY: A raw membership candidate is not accepted before the source hands off proof
                // for this same demanded instant. No extra window collection is needed for one point.
                usable = candidate && coverage.ProvenUntilExclusive > instant;

                if (coverage.IsComplete)
                {
                    break;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var original = failure;
        failure = GraphReadCleanup.Capture(batch, failure);
        result.CleanupFailed |= !ReferenceEquals(original, failure);
        original = failure;

        if (cursor is not null)
        {
            execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        result.CleanupFailed |= !ReferenceEquals(original, failure);
        original = failure;
        failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor);
        result.CleanupFailed |= !ReferenceEquals(original, failure);
        GraphReadCleanup.Throw(failure);

        return usable;
    }

    private sealed class RunResult
    {
        internal bool CleanupFailed;
        internal bool Exists;
        internal GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? Journey;
        internal GraphStopReason StopReason = GraphStopReason.Completed;
    }

    /// <summary>Owns one independently reconstructed incumbent, including old/new replacement overlap.</summary>
    private sealed class OutputOwner
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphReference<TGraphKey> _graph;
        private readonly GraphJourneyRequest _request;
        private long _reservations;

        private GraphJourneyStateStore<TNodeKey, TEdgeKey>? _state;

        public OutputOwner(
            GraphReference<TGraphKey> graph,
            GraphJourneyRequest request,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _request = request;
            _execution = execution;
        }

        internal GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? Candidate { get; private set; }

        internal bool CleanupFailed { get; private set; }

        internal void Bind(
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state
        ) => _state = state;

        internal void Zero(
            TNodeKey node
        )
            => Candidate = new GraphJourney<TGraphKey, TNodeKey, TEdgeKey>(
                new NodeReference<TGraphKey, TNodeKey>(_graph, node),
                _request.ReferenceTimeUtc,
                []);

        internal void Prepare(
            int index
        )
        {
            var state = _state ?? throw new InvalidOperationException("Timed reconstruction has no state owner.");

            if (Candidate is { } prior)
            {
                var primary = _request.Objective is GraphJourneyObjective.Fastest
                    ? state.Borrow(index)
                        .Arrival
                    - state.Borrow(index)
                        .FirstDeparture
                    : state.Borrow(index)
                        .Arrival;

                var priorPrimary = _request.Objective is GraphJourneyObjective.Fastest
                    ? prior.Duration.Ticks
                    : prior.ArrivalUtc.Ticks;

                if (primary == priorPrimary
                    && state.Borrow(index)
                        .Hops
                    == prior.Count)
                {
                    return;
                }
            }

            var replacement = GraphJourneyReconstruction.Create(
                _graph,
                state,
                index,
                _request.ReferenceTimeUtc,
                _execution);

            var old = Candidate;
            Candidate = replacement;
            _reservations += replacement.Count;

            if (old is not null)
            {
                _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, old.Count);
                old.Discard();
                _reservations -= old.Count;
                var failure = GraphReadCleanup.Release(_execution, old.Count, null, GraphRetainedRole.TimedOutputStep);
                CleanupFailed |= failure is not null;
                GraphReadCleanup.Throw(failure);
            }
        }

        internal Exception? Close(
            bool transfer,
            Exception? primary
        )
        {
            if (!transfer)
            {
                if (Candidate is { } discarded)
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, discarded.Count);
                    discarded.Discard();
                }

                Candidate = null;
            }

            var count = _reservations;
            _reservations = 0;
            var failure = GraphReadCleanup.Release(_execution, count, primary, GraphRetainedRole.TimedOutputStep);
            CleanupFailed |= !ReferenceEquals(primary, failure);

            if (CleanupFailed)
            {
                if (Candidate is { } discarded)
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, discarded.Count);
                    discarded.Discard();
                }

                Candidate = null;
            }

            return failure;
        }
    }
}
