namespace Doka.Graph;

/// <summary>Requires an explicit policy for both missing and repeated local clock values.</summary>
/// <param name="Gap">The response to a local value with no real UTC inverse.</param>
/// <param name="Fold">The response to a local value with two real UTC inverses.</param>
[PublicAPI]
public sealed record GraphClockResolution(
    GraphClockGap Gap,
    GraphClockFold Fold
)
{
    /// <summary>Checks the shared explicit-policy contract at preparation and direct resolution boundaries.</summary>
    internal void Validate()
    {
        if (Gap is not (GraphClockGap.SkipOccurrence
                or GraphClockGap.ShiftForward
                or GraphClockGap.FirstValidAfter
                or GraphClockGap.Error)
            || Fold is not (GraphClockFold.Earlier
                or GraphClockFold.Later
                or GraphClockFold.Both
                or GraphClockFold.Error))
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.InvalidClockPolicy,
                "Both gap and fold policies must be explicitly selected.",
                "resolution");
        }
    }
}

/// <summary>Owns at most two ordered UTC candidates without a per-boundary heap allocation.</summary>
internal ref struct CalendarClockCandidates
{
    private GraphExecutionScope? _execution;
    private long _first;
    private long _second;

    /// <summary>Gets the number of retained UTC inverses.</summary>
    internal int Count { get; private set; }

    /// <summary>Gets one inverse in increasing UTC order.</summary>
    internal readonly long this[
        int index
    ] => index switch
    {
        0 when Count > 0 => _first,
        1 when Count > 1 => _second,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>Reserves and canonicalizes one or two candidates before materializing their owner.</summary>
    internal static CalendarClockCandidates Create(
        GraphExecutionScope execution,
        long first,
        long? second = null
    )
    {
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(first, DateTime.MaxValue.Ticks);

        if (second is { } other)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(other);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(other, DateTime.MaxValue.Ticks);
        }

        var count = second is { } value && value != first
            ? 2
            : 1;

        execution.Retain(count, GraphRetainedRole.ClockCandidate);
        execution.Observations?.RecordWork(GraphObservationMetric.ClockCandidatesComposed, count);

        return new CalendarClockCandidates
        {
            _execution = execution,
            _first = second is { } earlier && earlier < first
                ? earlier
                : first,
            _second = second is { } later && later > first
                ? later
                : first,
            Count = count,
        };
    }

    /// <summary>Retains one newly discovered inverse before storing it, rejecting higher multiplicity.</summary>
    internal void Add(
        GraphExecutionScope execution,
        long utc
    )
    {
        if (_execution is not null
            && !ReferenceEquals(_execution, execution))
        {
            throw new InvalidOperationException("A candidate owner cannot combine different execution scopes.");
        }

        if ((Count > 0 && utc == _first)
            || (Count > 1 && utc == _second))
        {
            return;
        }

        if (Count is 2)
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.UnsupportedClockMap,
                "The local clock value has more than two real UTC inverses.",
                nameof(utc));
        }

        execution.Retain(1, GraphRetainedRole.ClockCandidate);
        _execution = execution;

        if (Count is 0)
        {
            _first = utc;
        }
        else if (utc < _first)
        {
            _second = _first;
            _first = utc;
        }
        else
        {
            _second = utc;
        }

        Count++;
        execution.Observations?.RecordWork(GraphObservationMetric.ClockCandidatesComposed);
    }

    /// <summary>Releases the unselected inverse while transferring the surviving inline value.</summary>
    internal void Select(
        bool later
    )
    {
        if (Count is not 2)
        {
            return;
        }

        if (later)
        {
            _first = _second;
        }

        _second = 0;
        Count = 1;
        _execution!.Release(1, GraphRetainedRole.ClockCandidate);
    }

    /// <summary>Releases ownership while preserving the original operation and cleanup failures.</summary>
    internal Exception? Release(
        Exception? primary = null
    )
    {
        var execution = _execution;
        var count = Count;
        _execution = null;
        Count = 0;
        _first = 0;
        _second = 0;

        return execution is null
            ? primary
            : GraphReadCleanup.Release(execution, count, primary, GraphRetainedRole.ClockCandidate);
    }

    /// <summary>Releases candidates for callers without a separate primary failure.</summary>
    public void Dispose() => GraphReadCleanup.Throw(Release());
}
