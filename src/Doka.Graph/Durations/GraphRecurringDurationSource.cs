namespace Doka.Graph;

/// <summary>Binds owned raw template meaning to one prepared rule and its current read-view cuts.</summary>
internal sealed class GraphRecurringDurationSource : IGraphDurationContributionSource
{
    private readonly PreparedCalendarRecurrence? _calendar;
    private readonly IGraphJourneyAvailabilitySource? _exceptions;
    private readonly PreparedGraphRecurrence? _periodic;
    private readonly GraphRecurringDurationTemplate _template;

    internal GraphRecurringDurationSource(
        GraphRecurringDurationTemplate template,
        PreparedGraphRecurrence rule,
        IGraphJourneyAvailabilitySource? exceptions = null
    )
    {
        _template = template;
        _periodic = rule;
        _exceptions = exceptions;
    }

    internal GraphRecurringDurationSource(
        GraphRecurringDurationTemplate template,
        PreparedCalendarRecurrence rule,
        IGraphJourneyAvailabilitySource? exceptions = null
    )
    {
        _template = template;
        _calendar = rule;
        _exceptions = exceptions;
    }

    public ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphDurationContributionCursor>(
            new GraphDurationContributionCursor(_template, _periodic, _calendar, _exceptions, demand, execution));
    }
}
