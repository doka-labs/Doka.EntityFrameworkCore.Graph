namespace Doka.Graph;

/// <summary>Adapts the shared original calendar selector to ordinary finite availability union.</summary>
internal sealed class CalendarRecurrenceRangeSource : CalendarOccurrenceCursor, IGraphRecurrenceRangeSource
{
    internal CalendarRecurrenceRangeSource(
        PreparedCalendarRecurrence rule,
        GraphTickRange coverage,
        GraphExecutionScope execution
    ) : base(rule, coverage, execution) { }

    public bool HasNextFor(
        CancellationToken cancellationToken
    ) => HasOccurrenceFor(cancellationToken);

    public GraphRecurrenceSegment ReadNext() => ReadNextFor(CancellationToken.None);

    public GraphRecurrenceSegment ReadNextFor(
        CancellationToken cancellationToken
    )
    {
        var occurrence = ReadOccurrenceFor(cancellationToken);

        return new GraphRecurrenceSegment(occurrence.OriginalStart, occurrence.OriginalEnd);
    }

    public void SkipBefore(
        long endExclusive
    ) => SkipOccurrencesBefore(endExclusive);

    public void SkipBeforeFor(
        long endExclusive,
        CancellationToken cancellationToken
    ) => SkipOccurrencesBeforeFor(endExclusive, cancellationToken);
}
