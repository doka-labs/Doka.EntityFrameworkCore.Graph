namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Finds a necessary immediate continuation without opening any outgoing duration authority.</summary>
internal static class GraphJourneyContinuation
{
    internal static async ValueTask<long> EarliestTargetArrivalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey target,
        long reference,
        long latestArrival,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphJourneyDiagnostics? diagnostics,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (latestArrival < reference)
        {
            return reference;
        }

        var reverse = direction switch
        {
            GraphTraversalDirection.Forward => GraphTraversalDirection.Reverse,
            GraphTraversalDirection.Reverse => GraphTraversalDirection.Forward,
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };

        // WHY: Zero is the availability-axis identity here, never an inferred missing edge duration.
        var identity = new GraphDurationContribution(
            new GraphJourneyTemporalRange(null, null),
            GraphDurationArithmetic.Constant(TimeSpan.Zero),
            BigInteger.Zero);

        var candidate = await FindAsync(
                source,
                target,
                new GraphJourneyTickInterval(reference, latestArrival),
                identity,
                false,
                reverse,
                execution,
                diagnostics,
                earliestAvailabilityPrefix: true,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: Null follows complete incoming adjacency and availability coverage. Preserve that
        // negative proof outside the inclusive arrival domain; an unknown prefix returns range instead.
        return candidate?.First ?? latestArrival + 1;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async ValueTask<GraphJourneyTickInterval?> FindAsync<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey node,
        GraphJourneyTickInterval range,
        GraphDurationContribution duration,
        bool initialFastest,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphJourneyDiagnostics? diagnostics,
        bool earliestAvailabilityPrefix,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (Demand(range, in duration, initialFastest, earliestAvailabilityPrefix) is not { } demand)
        {
            return range;
        }

        var preferred = GraphJourneyTickIntervals.BestEndpoint(
            range,
            in duration,
            initialFastest,
            execution.Observations);

        var fromFirst = preferred == range.First;
        GraphJourneyTickInterval? best = null;
        IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>? cursor = null;
        GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>? batch = null;
        Exception? failure = null;

        var complete = false;
        execution.Retain(1, GraphRetainedRole.SourceCursor);

        try
        {
            execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceOpens);
            cursor = await source
                .OpenJourneyEdgesAsync(node, direction, execution, cancellationToken)
                .ConfigureAwait(false);

            while (!complete)
            {
                execution.Checkpoint(cancellationToken);
                execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceReads);
                batch = await cursor
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false);

                RecordRead(execution, diagnostics, batch?.Count);

                if (batch is null)
                {
                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    var edge = batch[index];
                    var arc = edge.Arc;

                    if (!GraphArcRules.Admit(
                        source.Rules,
                        source.NodeComparer,
                        node,
                        direction,
                        in arc,
                        execution))
                    {
                        continue;
                    }

                    if (edge.Availability is null
                        || edge.Availability.IsUnbounded)
                    {
                        best = range;
                        complete = true;

                        break;
                    }

                    var candidate = await WindowsAsync(
                            edge.Availability,
                            demand,
                            range,
                            duration,
                            fromFirst,
                            execution,
                            earliestAvailabilityPrefix,
                            cancellationToken)
                        .ConfigureAwait(false);

                    best = Nearest(best, candidate, fromFirst);

                    if (best is { } found
                        && found.Contains(preferred))
                    {
                        complete = true;

                        break;
                    }
                }

                batch.Dispose();
                batch = null;
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(batch, failure);

        if (cursor is not null)
        {
            execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor));

        return best;
    }

    /// <summary>
    /// Returns the arrival demand of the departure range; null when it leaves the representable ticks.
    /// </summary>
    private static GraphTickRange? Demand(
        GraphJourneyTickInterval range,
        in GraphDurationContribution duration,

        // WHY: An initial fastest search cannot also prove an earliest-availability prefix.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        bool initialFastest,

        // WHY: An earliest-availability prefix is valid only on the unbounded identity departure axis.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        bool earliestAvailabilityPrefix
    )
    {
        if (earliestAvailabilityPrefix
            && (initialFastest
                || !duration.Domain.IsUnbounded
                || duration.Function.Intercept != 0
                || duration.Function.ChangeTicks != 0))
        {
            throw new ArgumentException("Earliest-prefix proof requires the unbounded identity departure axis.");
        }

        var firstArrival = range.First
            + GraphDurationArithmetic.EvaluateTicks(
                duration.Function,
                range.First,
                duration.OriginShift);

        var lastArrival = range.Last
            + GraphDurationArithmetic.EvaluateTicks(
                duration.Function,
                range.Last,
                duration.OriginShift);

        var lower = BigInteger.Min(firstArrival, lastArrival);
        var upper = BigInteger.Max(firstArrival, lastArrival);

        if (lower < DateTime.MinValue.Ticks
            || upper > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new GraphTickRange((long)lower, (long)upper + 1);
    }

    private static void RecordRead(
        GraphExecutionScope execution,
        GraphJourneyDiagnostics? diagnostics,
        int? count
    )
    {
        execution.Observations?.RecordWork(
            count is null
                ? GraphObservationMetric.EdgeSourceEofs
                : GraphObservationMetric.EdgeRowsReturned,
            count ?? 1);

        if (diagnostics is not null)
        {
            diagnostics.SourceReads++;
        }
    }

    private static async ValueTask<GraphJourneyTickInterval?> WindowsAsync(
        IGraphJourneyAvailabilitySource source,
        GraphTickRange demand,
        GraphJourneyTickInterval range,
        GraphDurationContribution duration,
        bool fromFirst,
        GraphExecutionScope execution,
        bool earliestAvailabilityPrefix,
        CancellationToken cancellationToken
    )
    {
        IGraphJourneyAvailabilityCursor? cursor = null;
        GraphJourneyWindowBatch? batch = null;
        GraphJourneyTickInterval? best = null;
        Exception? failure = null;
        execution.Retain(1, GraphRetainedRole.SourceCursor);

        try
        {
            execution.Checkpoint(cancellationToken);
            execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            cursor = await source
                .OpenAsync(demand, execution, cancellationToken)
                .ConfigureAwait(false);

            var previous = cursor.Coverage;
            previous.ValidateProgress(demand, null, false);

            while (!previous.IsComplete)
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

                if (batch is null)
                {
                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    execution.Checkpoint(cancellationToken);
                    execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
                    var candidate = GraphJourneyTickIntervals.Solve(
                        range,
                        in duration,
                        batch[index],
                        observations: execution.Observations);

                    best = Nearest(best, candidate, fromFirst);
                }

                batch.Dispose();
                batch = null;

                if (earliestAvailabilityPrefix && !previous.IsComplete)
                {
                    // WHY: This mode uses only the identity departure axis. R5 affine inverses need full proof.
                    if (best is not { } first
                        || first.First >= previous.ProvenUntilExclusive)
                    {
                        best = range;
                    }

                    break;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(batch, failure);

        if (cursor is not null)
        {
            execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor));

        return best;
    }

    private static GraphJourneyTickInterval? Nearest(
        GraphJourneyTickInterval? current,
        GraphJourneyTickInterval? candidate,
        bool fromFirst
    ) => current switch
    {
        null => candidate,
        { } prior => candidate switch
        {
            { } next when (fromFirst
                ? next.First < prior.First
                : next.Last > prior.Last) => next,
            _ => prior,
        },
    };
}
