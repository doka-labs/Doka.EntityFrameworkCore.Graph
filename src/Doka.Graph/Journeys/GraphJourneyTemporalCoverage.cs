namespace Doka.Graph;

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
