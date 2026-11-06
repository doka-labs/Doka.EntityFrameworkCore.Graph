namespace Doka.Graph;

/// <summary>Preserves true extended finite bounds separately from genuine infinity.</summary>
internal readonly record struct GraphJourneyTemporalRange
{
    internal GraphJourneyTemporalRange(
        BigInteger? startInclusive,
        BigInteger? endExclusive
    )
    {
        if (startInclusive is { } start
            && endExclusive is { } end
            && start >= end)
        {
            throw new ArgumentException("A true temporal domain must be positive.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
    }

    internal BigInteger? StartInclusive { get; }

    internal BigInteger? EndExclusive { get; }

    internal bool IsUnbounded => StartInclusive is null && EndExclusive is null;

    internal bool Contains(
        BigInteger ticks
    ) => (StartInclusive is not { } start || ticks >= start)
        && (EndExclusive is not { } end || ticks < end);

    internal bool Overlaps(
        GraphTickRange demand
    ) => !demand.IsEmpty
        && (StartInclusive is not { } start || start < demand.EndExclusive)
        && (EndExclusive is not { } end || end > demand.StartInclusive);
}

/// <summary>Reports handed-off demand coverage and separately proved mathematical source exhaustion.</summary>
internal readonly record struct GraphJourneyTemporalCoverage
{
    internal GraphJourneyTemporalCoverage(
        GraphTickRange requested,
        long provenUntilExclusive,
        bool isComplete,
        bool isSourceExhausted = false
    )
    {
        if (provenUntilExclusive < requested.StartInclusive
            || provenUntilExclusive > requested.EndExclusive
            || (isComplete && provenUntilExclusive != requested.EndExclusive))
        {
            throw new ArgumentException("Demand completion requires the complete proved prefix.");
        }

        Requested = requested;
        ProvenUntilExclusive = provenUntilExclusive;
        IsComplete = isComplete;
        IsSourceExhausted = isSourceExhausted;
    }

    internal GraphTickRange Requested { get; }

    internal long ProvenUntilExclusive { get; }

    internal bool IsComplete { get; }

    /// <summary>Gets a qualified proof that no undisclosed contribution can affect the requested upper tail.</summary>
    /// <remarks>
    /// Filtered demand EOF alone is insufficient: omitted contributions affecting times at or after
    /// Requested.EndExclusive withhold this certificate. It may accompany incomplete demand metadata.
    /// Returned domains retain their true bounds, but duration validation remains limited to the proved prefix.
    /// </remarks>
    internal bool IsSourceExhausted { get; }

    /// <summary>
    /// Gets whether complete demand coverage and the qualified global-tail certificate are both known.
    /// </summary>
    /// <remarks>Any terminal-gap inference must additionally respect the returned true domain bounds.</remarks>
    internal bool HasCompleteGlobalTailProof => IsComplete && IsSourceExhausted;

    /// <summary>Validates one cursor observation against its original demand and preceding proof.</summary>
    /// <remarks>Null output requires complete demand coverage, independently of source-global exhaustion.</remarks>
    internal void ValidateProgress(
        GraphTickRange expectedRequested,
        GraphJourneyTemporalCoverage? previous,
        bool endOfDemand
    )
    {
        if (Requested != expectedRequested
            || (endOfDemand && !IsComplete)
            || (previous is { } prior
                && (prior.Requested != expectedRequested
                    || ProvenUntilExclusive < prior.ProvenUntilExclusive
                    || (prior.IsComplete && !IsComplete)
                    || (prior.IsSourceExhausted && !IsSourceExhausted))))
        {
            throw new InvalidOperationException("A temporal source did not preserve its demand coverage proof.");
        }
    }
}

/// <summary>Opens availability independently for each demanded range under the same qualified source/view.</summary>
internal interface IGraphJourneyAvailabilitySource
{
    /// <summary>Gets a proved whole-source unbounded shape, never an inference from a loaded batch.</summary>
    bool IsUnbounded { get; }

    /// <summary>Opens after the consumer reserves cursor administration; requests need not be chronological.</summary>
    ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}

/// <summary>Produces true domains and truthful demand completion without exposing an open native reader.</summary>
internal interface IGraphJourneyAvailabilityCursor : IAsyncDisposable
{
    GraphJourneyTemporalCoverage Coverage { get; }

    /// <summary>Returns null only at complete demand EOF; that alone does not prove source-global exhaustion.</summary>
    ValueTask<GraphJourneyWindowBatch?> ReadAsync(
        int maximumWindows,
        CancellationToken cancellationToken
    );
}

/// <summary>Owns bounded true windows without reconstructing infinity from a clipped K endpoint.</summary>
internal sealed class GraphJourneyWindowBatch : GraphProjectionBatch<GraphJourneyTemporalRange>
{
    internal GraphJourneyWindowBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    internal void Append(
        BigInteger? startInclusive,
        BigInteger? endExclusive
    )
    {
        ReserveRow();

        try
        {
            CommitRow(new GraphJourneyTemporalRange(startInclusive, endExclusive));

            if (Execution.Observations is { } observations)
            {
                if (startInclusive is { } start)
                {
                    observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, start);
                }

                if (endExclusive is { } end)
                {
                    observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, end);
                }
            }
        }
        catch (Exception primary)
        {
            CancelRow(primary);

            throw;
        }
    }
}
