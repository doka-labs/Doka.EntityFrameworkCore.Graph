namespace Doka.Graph;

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
