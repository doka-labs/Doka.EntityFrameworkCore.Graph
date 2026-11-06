namespace Doka.Graph;

/// <summary>Retains one original selection before union, contribution clipping or exception subtraction.</summary>
internal readonly record struct GraphRecurrenceOccurrence
{
    internal GraphRecurrenceOccurrence(
        PreparedGraphRecurrence rule,
        Int128 position,
        Int128? start,
        Int128? end
    )
    {
        PeriodicRule = rule;
        Position = position;
        ValidOccurrenceNumber = position + 1;
        OriginalStart = start;
        OriginalEnd = end;
    }

    internal GraphRecurrenceOccurrence(
        PreparedCalendarRecurrence rule,
        long position,
        long? validOccurrenceNumber,
        int selectedPartner,
        Int128 start,
        Int128 end
    )
    {
        CalendarRule = rule;
        Position = position;
        ValidOccurrenceNumber = validOccurrenceNumber;
        SelectedPartner = selectedPartner;
        OriginalStart = start;
        OriginalEnd = end;
    }

    internal PreparedGraphRecurrence? PeriodicRule { get; }

    internal PreparedCalendarRecurrence? CalendarRule { get; }

    internal Int128 Position { get; }

    internal Int128? ValidOccurrenceNumber { get; }

    internal int SelectedPartner { get; }

    internal Int128? OriginalStart { get; }

    internal Int128? OriginalEnd { get; }
}

/// <summary>Separates a finite selected index interval from a genuinely unlimited upper index.</summary>
internal readonly record struct GraphPeriodicIndexRange(
    Int128 First,
    Int128? Last
)
{
    internal bool IsEmpty => Last is { } last && First > last;
}
