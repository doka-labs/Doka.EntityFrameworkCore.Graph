namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Runs one exact lifted best-first engine, with only qualified reductions varied for comparison.</summary>
internal sealed partial class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphJourneyAgenda<TNodeKey, TEdgeKey> _agenda;
    private readonly GraphJourneyRangeObligations _boundaries;
    private readonly DateTime? _delayDeadline;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphTraversalDirection _direction;
    private readonly GraphExecutionScope _execution;
    private readonly GraphJourneyReduction _reductions;
    private readonly GraphJourneyRequest _request;
    private readonly IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TNodeKey _target;
    private readonly bool _translation;
    private int _best = -1;
    private Action<int>? _candidateChanged;
    private bool _cleanupFailed;
    private bool _delayUnproved;
    private BigInteger? _targetArrivalFloor;
    private bool _targetArrivalQualificationAttempted;

    internal GraphJourneySearch(
        IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphJourneyReduction reductions,
        GraphJourneyDiagnostics? diagnostics,
        DateTime? delayDeadline = null
    )
    {
        _source = source;
        _target = target;
        _request = request;
        _direction = direction;
        _execution = execution;
        _delayDeadline = delayDeadline;
        _reductions = reductions;
        _diagnostics = diagnostics;
        _translation = (reductions & GraphJourneyReduction.R4) != 0 && source.IsTimeTranslationInvariant;

        diagnostics?.TranslationUsed = _translation;

        State = new GraphJourneyStateStore<TNodeKey, TEdgeKey>(
            execution,
            source.NodeComparer,
            request,
            reductions,
            _translation,
            diagnostics);

        _agenda = new GraphJourneyAgenda<TNodeKey, TEdgeKey>(
            execution,
            request.Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            diagnostics);

        _boundaries = new GraphJourneyRangeObligations(execution);
    }

    private bool TargetArrivalExcluded => _targetArrivalFloor is { } floor
        && floor > (_request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks);

    internal GraphJourneyStateStore<TNodeKey, TEdgeKey> State { get; }

    internal bool CleanupFailed => _cleanupFailed || State.CleanupFailed || _agenda.CleanupFailed;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        State.ObserveOwnership(GraphJourneyOwnershipBoundary.BeforeCleanup);
        var failure = await GraphReadCleanup
            .CaptureAsync(_agenda, null)
            .ConfigureAwait(false);

        if (_best >= 0)
        {
            failure = State.CaptureRelease(_best, failure);
            _best = -1;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.IncumbentAlias);
        }

        failure = GraphReadCleanup.Capture(_boundaries, failure);
        failure = GraphReadCleanup.Capture(State, failure);
        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    internal async ValueTask<int> RunAsync(
        GraphJourneyNodeFacts<TNodeKey> start,
        Action<int>? candidateChanged,
        CancellationToken cancellationToken
    )
    {
        _candidateChanged = candidateChanged;

        var initial = State.Initial(start);
        Exception? seedFailure = null;

        try
        {
            await AddAsync(new StateWork(_execution, State, initial, Priority(initial)), cancellationToken)
                .ConfigureAwait(false);

            if (_diagnostics is not null)
            {
                _diagnostics.Seeds++;
            }
        }
        catch (Exception primary)
        {
            seedFailure = primary;
        }

        GraphReadCleanup.Throw(State.CaptureRelease(initial, seedFailure));

        while (true)
        {
            _execution.Checkpoint(cancellationToken);
            State.ObserveOwnership(GraphJourneyOwnershipBoundary.Published);

            if (TryFinish(out var finished))
            {
                return finished;
            }

            var work = _agenda.Pop();

            if (work is null)
            {
                _boundaries.Throw();

                return -1;
            }

            var more = false;

            if (State.IsCurrent(work.Parent))
            {
                more = work switch
                {
                    StateWork state => await ExpandAsync(state, cancellationToken)
                        .ConfigureAwait(false),
                    DiscoveryWork discovery => await DiscoverAsync(discovery, cancellationToken)
                        .ConfigureAwait(false),
                    GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> departure
                        => await PrepareAsync(departure, cancellationToken)
                            .ConfigureAwait(false),
                    IntervalWork interval => await TraverseAsync(interval, cancellationToken)
                        .ConfigureAwait(false),
                    GraphJourneyWideWork<TNodeKey, TEdgeKey> wide
                        => await wide
                            .ReadAsync(cancellationToken)
                            .ConfigureAwait(false),
                    _ => throw new InvalidOperationException("The journey agenda contains an unknown work owner."),
                };
            }

            if (more)
            {
                ClampPriority(work);
                _agenda.Requeue();
            }
            else
            {
                await _agenda
                    .CompleteAsync()
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Decides the search when no agenda work can still improve it; throws a proven boundary.</summary>
    private bool TryFinish(
        out int result
    )
    {
        result = -1;

        if (_delayUnproved || TargetArrivalExcluded)
        {
            // WHY: The restricted attempt cannot publish its incumbent after losing its delay proof.
            // A negative incoming proof excludes all nonempty journeys in the current request.
            return true;
        }

        var minimum = _agenda.Minimum;
        var optimize = _request.Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest;

        if (_best >= 0
            && (!optimize
                || ((minimum is null
                        || Priority(_best)
                            .CompareTo(minimum.Value)
                        <= 0)
                    && (_boundaries.Minimum is null
                        || Priority(_best)
                            .CompareTo(_boundaries.Minimum.Value)
                        <= 0))))
        {
            result = _best;

            return true;
        }

        if (optimize
            && _boundaries.Minimum is { } boundary
            && (minimum is null || boundary.CompareTo(minimum.Value) < 0))
        {
            _boundaries.Throw();
        }

        return false;
    }
}
