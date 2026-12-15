namespace Doka.Graph;

/// <summary>Shares resolved execution limits across all stages that produce one logical answer.</summary>
/// <remarks>
/// Create at actual execution or first stream demand. Bounded counters support concurrent acquisitions,
/// but this does not authorize overlapping DbContext operations. Record, reader and buffer owners still
/// release their own resources; this counter-only scope owns no disposable resources or public session.
/// </remarks>
internal sealed partial class GraphExecutionScope
{
    private readonly CancellationToken _cancellationToken;
    private readonly GraphQueryOptions _effectiveLimits;
    private readonly Int128 _elapsedLimitProduct;
    private readonly long _startedTimestamp;
    private readonly TimeProvider? _timeProvider;
    private long _peakRetained;
    private GraphBudgetCounter _retained;
    private GraphBudgetCounter _transitions;

    /// <summary>Starts the ordinary execution path with its caller's operation cancellation.</summary>
    internal GraphExecutionScope(
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) : this(options, timeProvider: null, observations: null, cancellationToken: cancellationToken) { }

    /// <summary>Starts one actual execution with validated effective options and a monotonic time source.</summary>
    internal GraphExecutionScope(
        GraphQueryOptions options,
        TimeProvider? timeProvider,
        GraphExecutionObservations? observations,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _effectiveLimits = options;
        _cancellationToken = cancellationToken;
        _timeProvider = timeProvider;
        _transitions = new GraphBudgetCounter(options.MaxExaminedTransitions);
        _retained = new GraphBudgetCounter(options.MaxRetainedSearchStates);
        _peakRetained = options.MaxRetainedSearchStates is null
            ? -1
            : 0;

        if (options.MaxElapsedTime is { } elapsed)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            var frequency = _timeProvider.TimestampFrequency;

            if (frequency <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timeProvider),
                    "The execution time provider must have a positive timestamp frequency.");
            }

            _elapsedLimitProduct = (Int128)elapsed.Ticks * frequency;
            _startedTimestamp = _timeProvider.GetTimestamp();
        }

        Observations = observations ?? GraphExecutionObservationContext.Current;
        Observations?.Bind();
    }

    /// <summary>Gets an explicit collector or the enabled logical diagnostic owner's fixed ledger.</summary>
    /// <remarks>Ordinary executions and trace-only sampling allocate no numeric collector.</remarks>
    internal GraphExecutionObservations? Observations { get; }

    /// <summary>Gets whether a checkpoint can consult the operation's elapsed-time provider.</summary>
    internal bool HasElapsedTimeLimit => _effectiveLimits.MaxElapsedTime is not null;

    /// <summary>Gets consumed transition work, or null when no examination bound is being measured.</summary>
    internal long? ExaminedTransitions => _transitions.Consumed;

    /// <summary>Gets retained logical records, or null when no retained-record bound is being measured.</summary>
    internal long? RetainedRecords => _retained.Consumed;

    /// <summary>Gets the greatest completed retained reservation count, or null when unmeasured.</summary>
    /// <remarks>
    /// A concurrent Retain may still be publishing its peak; completed work includes all reservations.
    /// </remarks>
    internal long? PeakRetainedRecords
    {
        get
        {
            var peak = Volatile.Read(ref _peakRetained);

            return peak < 0
                ? null
                : peak;
        }
    }

    /// <summary>Observes a native batch's remaining work capacity without charging or reserving transitions.</summary>
    /// <remarks>Null means unmeasured; each examined transition still requires its actual acquisition.</remarks>
    internal long? RemainingTransitions => Remaining(_transitions.Remaining, _parent?.RemainingTransitions);

    /// <summary>Observes remaining retained capacity before choosing a bounded native batch size.</summary>
    /// <remarks>
    /// The owner must reserve the actual records before materialization; this is only an observation.
    /// </remarks>
    internal long? RemainingRetainedRecords => Remaining(_retained.Remaining, _parent?.RemainingRetainedRecords);

    /// <summary>Gets the immutable operation token for native calls that also receive a demand token.</summary>
    internal CancellationToken CancellationToken => _cancellationToken;

    /// <summary>Checks an additional read demand without replacing the immutable operation cancellation.</summary>
    internal void Checkpoint(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: The additional demand token was checked above; now check the stored operation token and limits.
        // ReSharper disable once MethodSupportsCancellation
        Checkpoint();
    }

    /// <summary>Checks cancellation and time without blocking a cardinally exhausted final proof check.</summary>
    internal void Checkpoint()
    {
        // WHY: The parent checks the shared operation token; the overload adds a separate read-demand token.
        // ReSharper disable once MethodSupportsCancellation
        _parent?.Checkpoint();
        _cancellationToken.ThrowIfCancellationRequested();

        if (_effectiveLimits.MaxElapsedTime is not null
            && _timeProvider is not null)
        {
            // WHY: Cross-products preserve tick comparisons without double rounding or long overflow.
            // Unsigned subtraction admits ordinary signed timestamp wrap; the provider must remain
            // monotonic and checkpoints cannot infer elapsed time across a complete counter cycle.
            var elapsedUnits = unchecked((ulong)(_timeProvider.GetTimestamp() - _startedTimestamp));

            if ((Int128)elapsedUnits * TimeSpan.TicksPerSecond >= _elapsedLimitProduct)
            {
                throw CreateBudgetExceededException(GraphBudgetKind.ElapsedTime);
            }
        }
    }

    /// <summary>Acquires one unit immediately before examining a concrete edge from a concrete state.</summary>
    internal void AcquireTransition()
    {
        // WHY: This operation uses the stored execution token; there is no additional read-demand token to pass.
        // ReSharper disable once MethodSupportsCancellation
        Checkpoint();

        if (!_transitions.TryAcquire(1))
        {
            throw CreateBudgetExceededException(GraphBudgetKind.ExaminedTransitions);
        }

        if (_parent is not null)
        {
            try
            {
                _parent.AcquireTransition();
            }
            catch
            {
                // WHY: No examination occurred when an enclosing ceiling rejected acquisition.
                // Return only this unsuccessful child's provisional credit, never examined work.
                _transitions.Release(1);

                throw;
            }
        }

        if (_parent is null)
        {
            Observations?.RecordWork(GraphObservationMetric.ExaminedTransitions);
        }
    }

    /// <summary>Reserves a known logical-record increase before materializing it.</summary>
    internal void Retain(
        long count,
        GraphRetainedRole role = GraphRetainedRole.Unclassified
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        // WHY: This operation uses the stored execution token; there is no additional read-demand token to pass.
        // ReSharper disable once MethodSupportsCancellation
        Checkpoint();

        if (_parent is not null)
        {
            RetainInParent(_parent, count, role);

            return;
        }

        if (Observations is not null)
        {
            // WHY: Locking only after CAS would let concurrent ledger events reverse their real counter order.
            lock (Observations.Gate)
            {
                if (!_retained.TryAcquire(count, out var observedRetained))
                {
                    throw CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                }

                if (observedRetained is { } observedAcquired)
                {
                    ObserveRetainedPeak(observedAcquired);
                }

                Observations.Acquired(count, role, observedRetained);
            }

            return;
        }

        if (!_retained.TryAcquire(count, out var retained))
        {
            throw CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        if (retained is { } acquired)
        {
            ObserveRetainedPeak(acquired);
        }
    }

    /// <summary>Releases actual retained ownership even after cancellation or elapsed-budget exhaustion.</summary>
    /// <remarks>Owners must also dispose readers and release their buffers; this only updates accounting.</remarks>
    internal void Release(
        long count,
        GraphRetainedRole role = GraphRetainedRole.Unclassified
    )
    {
        if (_parent is { } parent)
        {
            _retained.Release(count);
            parent.Release(count, role);

            return;
        }

        if (Observations is not { } observations)
        {
            _retained.Release(count);

            return;
        }

        lock (observations.Gate)
        {
            _retained.Release(count);
            observations.Released(count, role, _retained.Consumed);
        }
    }

    /// <summary>Releases one real combined total, then its role decomposition in that same observed event.</summary>
    internal void ReleaseMany(
        ReadOnlySpan<GraphRetainedRelease> releases
    )
    {
        long total = 0;

        // WHY: Validate and sum all releases with checked arithmetic before changing retained ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < releases.Length; index++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(releases[index].Count);
            total = checked(total + releases[index].Count);
        }

        if (_parent is { } parent)
        {
            _retained.Release(total);
            parent.ReleaseMany(releases);

            return;
        }

        if (Observations is null)
        {
            _retained.Release(total);

            return;
        }

        lock (Observations.Gate)
        {
            _retained.Release(total);
            Observations.ReleasedMany(releases, total, _retained.Consumed);
        }
    }

    /// <summary>
    /// Creates an owned error after a genuine acquisition or native-capacity failure has been proved.
    /// </summary>
    /// <remarks>
    /// The existing scope is its identity; successful operations allocate no extra identity object.
    /// </remarks>
    internal GraphBudgetExceededException CreateBudgetExceededException(
        GraphBudgetKind budget
    ) => new(budget, this, _effectiveLimits);

    /// <summary>
    /// Tests execution ownership independently of the failure's later cleanup history.
    /// </summary>
    internal bool IsOwnedBudgetFailure(
        GraphBudgetExceededException failure
    ) => ReferenceEquals(this, failure.ExecutionOwner)
        || (failure.ExecutionOwner is { } owner && SharesExecution(owner));

    /// <summary>Allows an optional stop only for this execution's forward budget failure.</summary>
    /// <remarks>Known cleanup origin survives relaying the original exception as a later read failure.</remarks>
    internal bool IsEligibleBudgetStop(
        GraphBudgetExceededException failure
    ) => IsOwnedBudgetFailure(failure) && !failure.HasCleanupOrigin;

    private void ObserveRetainedPeak(
        long acquired
    )
    {
        var peak = Volatile.Read(ref _peakRetained);

        while (acquired > peak)
        {
            // WHY: Another owner can release immediately after acquisition; a later Consumed read loses that peak.
            var observed = Interlocked.CompareExchange(ref _peakRetained, acquired, peak);

            if (observed == peak)
            {
                return;
            }

            peak = observed;
        }
    }
}
