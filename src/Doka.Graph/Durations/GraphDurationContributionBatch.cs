namespace Doka.Graph;

/// <summary>Owns bounded contribution rows under the existing projection accounting and disposal discipline.</summary>
internal sealed class GraphDurationContributionBatch : GraphProjectionBatch<GraphDurationContribution>
{
    internal GraphDurationContributionBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    internal void Append(
        BigInteger? startInclusive,
        BigInteger? endExclusive,
        GraphDurationFunction function,
        BigInteger originShift
    )
    {
        ReserveRow();

        try
        {
            CommitRow(
                new GraphDurationContribution(
                    new GraphJourneyTemporalRange(startInclusive, endExclusive),
                    function,
                    originShift));

            if (Execution.Observations is { } observations)
            {
                if (startInclusive is { } start)
                {
                    observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in start);
                }

                if (endExclusive is { } end)
                {
                    observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in end);
                }

                observations.ObserveMagnitude(GraphObservationNumeric.DurationOrigin, in originShift);
                var intercept = (BigInteger)function.Intercept;
                var change = new BigInteger(function.ChangeTicks);
                var elapsed = new BigInteger(function.ElapsedTicks);
                observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in intercept);
                observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in change);
                observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in elapsed);
            }
        }
        catch (Exception primary)
        {
            CancelRow(primary);

            throw;
        }
    }
}
