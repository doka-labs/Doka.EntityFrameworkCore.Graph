namespace Doka.Graph;

/// <summary>Owns at most two positive selected windows before logical counting and contribution filtering.</summary>
internal ref struct CalendarResolvedOccurrence
{
    private readonly GraphExecutionScope _execution;
    private Int128 _firstStart;
    private Int128 _firstEnd;
    private Int128 _secondStart;
    private Int128 _secondEnd;
    private int _firstPartner;
    private int _secondPartner;
    private int _selectedPartners;

    /// <summary>Starts an empty owner without allocating a candidate collection.</summary>
    internal CalendarResolvedOccurrence(
        GraphExecutionScope execution
    )
    {
        _execution = execution;
    }

    /// <summary>Gets the number of positive selected partners, independently of logical Count.</summary>
    internal int Count { get; private set; }

    /// <summary>Gets one owned original UTC start without materializing a second record.</summary>
    internal readonly Int128 StartAt(
        int index
    ) => index switch
    {
        0 when Count > 0 => _firstStart,
        1 when Count > 1 => _secondStart,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>Gets one owned excluded UTC end without constructing an intermediate segment.</summary>
    internal readonly Int128 EndAt(
        int index
    ) => index switch
    {
        0 when Count > 0 => _firstEnd,
        1 when Count > 1 => _secondEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>Gets original composition rank even when an earlier selected partner was omitted.</summary>
    internal readonly int PartnerAt(
        int index
    ) => index switch
    {
        0 when Count > 0 => _firstPartner,
        1 when Count > 1 => _secondPartner,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>Validates a selected pair and reserves its actual record before storing either boundary.</summary>
    internal void Add(
        Int128 start,
        Int128 end,
        GraphGeneratedWindowPolicy policy
    )
    {
        var partner = _selectedPartners++;

        if (start >= end)
        {
            if (policy is GraphGeneratedWindowPolicy.SkipOccurrence)
            {
                return;
            }

            throw new GraphRecurrenceException(
                start == end
                    ? GraphRecurrenceFailureReason.EmptyGeneratedWindow
                    : GraphRecurrenceFailureReason.ReversedGeneratedWindow,
                "A selected generated calendar window is not positive.",
                nameof(end));
        }

        if (Count == 2)
        {
            throw new InvalidOperationException("A calendar occurrence cannot select more than two partners.");
        }

        _execution.Retain(1, GraphRetainedRole.CalendarOccurrence);

        if (Count == 0)
        {
            _firstPartner = partner;
            _firstStart = start;
            _firstEnd = end;
        }
        else
        {
            _secondPartner = partner;
            _secondStart = start;
            _secondEnd = end;
        }

        Count++;
        _execution.Observations?.RecordWork(GraphObservationMetric.ClockPartnersComposed);

        if (_execution.Observations is { } observations)
        {
            var first = (BigInteger)start;
            var last = (BigInteger)end;
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in first);
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in last);
        }
    }

    /// <summary>Clears payloads before releasing their ownership, preserving an earlier operation failure.</summary>
    internal Exception? Release(
        Exception? primary = null
    )
    {
        var count = Count;
        Count = 0;
        _firstStart = 0;
        _firstEnd = 0;
        _secondStart = 0;
        _secondEnd = 0;
        _firstPartner = 0;
        _secondPartner = 0;
        _selectedPartners = 0;

        return count == 0
            ? primary
            : GraphReadCleanup.Release(_execution, count, primary, GraphRetainedRole.CalendarOccurrence);
    }
}
