namespace Doka.Graph;

/// <summary>Owns the least unresolved mathematical boundary, never an out-of-DateTime search state.</summary>
internal sealed class GraphJourneyRangeObligations : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private GraphDurationFailureReason? _duration;

    public GraphJourneyRangeObligations(
        GraphExecutionScope execution
    )
    {
        _execution = execution;
    }

    /// <summary>Gets the least unresolved family lower pair, or null when no boundary was retained.</summary>
    internal GraphJourneyPriority? Minimum { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Minimum is not null)
        {
            Minimum = null;
            _execution.Release(1, GraphRetainedRole.BoundarySummary);
        }
    }

    /// <summary>Reserves the first summary and replaces its value only with a strictly smaller lower pair.</summary>
    internal void Add(
        GraphJourneyPriority lower,
        bool duration
    )
    {
        if (Minimum is { } previous
            && previous.CompareTo(lower) <= 0)
        {
            return;
        }

        if (Minimum is null)
        {
            _execution.Retain(1, GraphRetainedRole.BoundarySummary);
        }

        Minimum = lower;
        _execution.Observations?.ObserveMagnitude(GraphObservationNumeric.BoundaryPrimary, lower.Primary);
        _duration = duration
            ? GraphDurationFailureReason.NotRepresentable
            : null;
    }

    /// <summary>Reports the retained cause after required tied valid work closes.</summary>
    internal void Throw()
    {
        if (Minimum is null)
        {
            return;
        }

        if (_duration is { } reason)
        {
            throw new GraphDurationException(reason);
        }

        throw new GraphJourneyException(GraphJourneyFailureReason.ArrivalNotRepresentable);
    }
}
