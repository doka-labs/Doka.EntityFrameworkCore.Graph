namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Coordinates all journey terminals, one execution scope and independent timed output ownership.</summary>
internal sealed partial class GraphJourneyTraversal<TGraphKey, TNodeKey, TEdgeKey>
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

    private GraphExecutionScope CreateExecution(

        // WHY: The execution setup rejects a null start key before the caller searches from it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        TNodeKey start,

        // WHY: The execution setup rejects a null target key before the caller searches toward it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        TNodeKey target,

        // WHY: The execution setup rejects a null request before the caller runs it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        GraphJourneyRequest request,

        // WHY: The execution setup admits only the forward and reverse directions the caller supports.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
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

        return new GraphExecutionScope(
            GraphQueryOptions.Resolve(options, _defaults, _hardLimits),
            _timeProvider,
            _diagnostics?.Observations,
            cancellationToken);
    }

    private GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey> CreateSearch(
        GraphJourneyNodeFacts<TNodeKey> destination,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphJourneyDiagnostics? diagnostics,
        DateTime? delayDeadline = null
    ) => new(
        _source,
        destination.Inspection.CanonicalKey,
        request,
        direction,
        execution,
        _reductions,
        diagnostics,
        delayDeadline);

    /// <summary>Closes the output, then applies the exploratory budget-stop or rethrows.</summary>
    private static void Finish(
        RunResult result,
        GraphExecutionScope execution,
        OutputOwner output,
        GraphJourneyDiagnostics? diagnostics,
        bool exploratory,
        Exception? failure,
        CancellationToken cancellationToken
    )
    {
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

        diagnostics?.Snapshot = execution.Observations?.Capture();

        if (failure is not null
            && !partial)
        {
            GraphReadCleanup.Throw(failure);
        }

        result.Journey = output.Candidate;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        var execution = CreateExecution(start, target, request, direction, options, cancellationToken);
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
                    var restrictedRequest = !exploratory && !same && (_reductions & GraphJourneyReduction.R7) != 0
                        ? GraphJourneyDelay.Latest(request, execution, source.Availability)
                        : null;

                    // WHY: A whole-relation translation proof already reduces the initial family to
                    // readiness, including negative searches. It never needs a second attempt.
                    if (restrictedRequest is not null
                        && (_reductions & GraphJourneyReduction.R4) != 0
                        && _source.IsTimeTranslationInvariant)
                    {
                        restrictedRequest = null;
                    }

                    search = CreateSearch(
                        destination,
                        restrictedRequest ?? request,
                        direction,
                        execution,
                        diagnostics,
                        restrictedRequest?.LatestArrivalUtc);

                    output.Bind(search.State);
                    var winner = await search
                        .RunAsync(
                            source,
                            exploratory && request.Objective is not GraphJourneyObjective.Existence
                                ? output.Prepare
                                : null,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (winner < 0
                        && restrictedRequest is not null)
                    {
                        // WHY: An earlier departure may still meet the deadline. Close all speculative
                        // ownership first. Cleanup failures must propagate instead of triggering a retry.
                        var restricted = search;
                        search = null;
                        await restricted
                            .DisposeAsync()
                            .ConfigureAwait(false);

                        search = CreateSearch(destination, request, direction, execution, diagnostics);
                        output.Bind(search.State);
                        winner = await search
                            .RunAsync(source, null, cancellationToken)
                            .ConfigureAwait(false);
                    }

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

        Finish(
            result,
            execution,
            output,
            diagnostics,
            exploratory,
            failure,
            cancellationToken);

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

        return node.Inspection.Exists
            ? node
            : throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
    }

    private static bool ContainsInstant(
        GraphJourneyWindowBatch batch,
        long instant,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var candidate = false;

        for (var index = 0; index < batch.Count; index++)
        {
            execution.Checkpoint(cancellationToken);
            execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
            candidate |= batch[index]
                .Contains(instant);
        }

        return candidate;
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
                    candidate |= ContainsInstant(batch, instant, execution, cancellationToken);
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
}
