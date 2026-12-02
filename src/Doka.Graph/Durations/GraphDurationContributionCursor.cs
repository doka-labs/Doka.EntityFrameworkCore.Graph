namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Closes only the next proved raw-duration prefix over the shared original occurrence selectors.</summary>
internal sealed partial class GraphDurationContributionCursor : IGraphDurationContributionCursor
{
    private readonly PreparedCalendarRecurrence? _calendar;

    private readonly PriorityQueue<GraphDurationContribution, BigInteger?> _calendarRows = new(
        Comparer<BigInteger?>.Create(GraphRecurrenceContribution.CompareStarts));

    private readonly GraphTickRange _demand;
    private readonly IGraphJourneyAvailabilitySource? _exceptions;
    private readonly GraphExecutionScope _execution;
    private readonly PreparedGraphRecurrence? _periodic;
    private readonly List<GraphDurationContribution> _rows = [];
    private readonly List<PeriodicStream> _streams = [];
    private readonly GraphRecurringDurationTemplate _template;
    private CalendarOccurrenceCursor? _calendarCursor;
    private bool _calendarEnded;
    private bool _calendarReserved;
    private bool _capacityClosed;
    private bool _completed;
    private GraphRecurrenceCutCursor? _cuts;
    private bool _cutsReserved;
    private bool _disposed;
    private bool _initialized;
    private BigInteger _sweep;

    internal GraphDurationContributionCursor(
        GraphRecurringDurationTemplate template,
        PreparedGraphRecurrence? periodic,
        PreparedCalendarRecurrence? calendar,
        IGraphJourneyAvailabilitySource? exceptions,
        GraphTickRange demand,
        GraphExecutionScope execution
    )
    {
        _template = template;
        _periodic = periodic;
        _calendar = calendar;
        _exceptions = exceptions;
        _demand = demand;
        _execution = execution;
        _sweep = demand.StartInclusive;
        Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
    }

    public GraphJourneyTemporalCoverage Coverage { get; private set; }

    public async ValueTask<GraphDurationContributionBatch?> ReadAsync(
        int maximumContributions,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumContributions);
        GraphDurationContributionBatch? output = null;

        try
        {
            _execution.Checkpoint(cancellationToken);

            if (Coverage.IsComplete)
            {
                return null;
            }

            if (!_initialized)
            {
                await InitializeAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            Sweep(maximumContributions, ref output, cancellationToken);

            var sourceExhausted = _calendarCursor?.IsSourceExhausted ?? false;

            if (_completed)
            {
                GraphReadCleanup.Throw(
                    await DisposeOwnersAsync(null)
                        .ConfigureAwait(false));
            }

            // WHY: True row domains are not operational clamps. Only this prefix has closed every
            // possible overlapping source; consumers must carry this coverage with borrowed/raw facts.
            Coverage = new GraphJourneyTemporalCoverage(
                _demand,
                (long)_sweep,
                _completed,
                _completed && sourceExhausted);

            return output;
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Capture(output, primary);
            failure = await DisposeOwnersAsync(failure)
                .ConfigureAwait(false);

            _disposed = true;
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GraphReadCleanup.Throw(
            await DisposeOwnersAsync(null)
                .ConfigureAwait(false));
    }

    private async ValueTask<Exception?> DisposeOwnersAsync(
        Exception? primary
    )
    {
        var calendar = _calendarCursor;
        _calendarCursor = null;
        var cuts = _cuts;
        _cuts = null;

        if (calendar is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        var failure = GraphReadCleanup.Capture(calendar, primary);

        if (cuts is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cuts, failure)
            .ConfigureAwait(false);

        var rows = _rows.Count + (long)_calendarRows.Count;
        var continuations = _streams.Count
            + (long)(_calendarReserved
                ? 1
                : 0)
            + (_cutsReserved
                ? 1
                : 0);

        var observations = _execution.Observations;
        var rowCapacity = observations is null
            ? 0
            : _rows.Capacity;

        var calendarCapacity = observations is null
            ? 0
            : _calendarRows.Capacity;

        var streamCapacity = observations is null
            ? 0
            : _streams.Capacity;

        _streams.Clear();
        _rows.Clear();
        _calendarRows.Clear();
        _calendarReserved = false;
        _cutsReserved = false;

        try
        {
            _rows.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            _streams.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            _calendarRows.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        if (!_capacityClosed)
        {
            // WHY: Actual trimming retries must survive failure, while active storage withdraws once.
            _capacityClosed = true;
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, rowCapacity, 0);
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, calendarCapacity, 0);
            observations?.ChangeCapacity(GraphObservationStorage.DurationStreams, streamCapacity, 0);
        }

        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(rows, GraphRetainedRole.DurationWorkingRow),
            new(continuations, GraphRetainedRole.TemporalContinuation),
        ];

        return GraphReadCleanup.ReleaseMany(_execution, releases, failure);
    }

    /// <summary>Owns one original section's scalar index continuation, not a buffered occurrence relation.</summary>
    private sealed class PeriodicStream
    {
        internal bool Analytic;
        internal GraphJourneyTemporalRange Domain;
        internal GraphDurationFunction Function;
        internal UtcPeriodOccurrenceCursor Occurrences;
    }
}
