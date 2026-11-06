namespace Doka.Graph;

/// <summary>Binds one prepared recurrence and its true rule-local cuts to an actual Journey read view.</summary>
internal sealed class GraphRecurrenceAvailabilitySource : IGraphJourneyAvailabilitySource
{
    private readonly PreparedCalendarRecurrence? _calendar;
    private readonly IGraphJourneyAvailabilitySource? _exceptions;
    private readonly PreparedGraphRecurrence? _periodic;

    internal GraphRecurrenceAvailabilitySource(
        PreparedGraphRecurrence rule,
        IGraphJourneyAvailabilitySource? exceptions = null
    )
    {
        _periodic = rule;
        _exceptions = exceptions;
    }

    internal GraphRecurrenceAvailabilitySource(
        PreparedCalendarRecurrence rule,
        IGraphJourneyAvailabilitySource? exceptions = null
    )
    {
        _calendar = rule;
        _exceptions = exceptions;
    }

    public bool IsUnbounded
    {
        get
        {
            if (_periodic is not { } rule
                || _exceptions is not null
                || rule.Bounds.AvailabilityEndUtc is not null
                || (GraphRecurrenceContribution.LastPeriodicIndex(rule) is { } last && last < 0)
                || !UtcPeriodOccurrenceCursor.IsConnected(rule))
            {
                return false;
            }

            var union = UtcPeriodOccurrenceCursor.ConnectedUnion(rule);

            return union.Start is null && union.End is null;
        }
    }

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(
            new GraphRecurrenceAvailabilityCursor(_periodic, _calendar, _exceptions, demand, execution));
    }
}
