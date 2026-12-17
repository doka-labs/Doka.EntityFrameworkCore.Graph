namespace Doka.Graph;

internal sealed partial class GraphExecutionScope
{
    private readonly GraphExecutionScope? _parent;
    private GraphExecutionScope? _activeParticipant;

    private GraphExecutionScope(
        GraphExecutionScope parent,
        GraphQueryOptions options
    )
    {
        options.Validate();
        _parent = parent;
        _effectiveLimits = GraphQueryOptions.Resolve(options, hardLimits: parent._effectiveLimits);
        _cancellationToken = parent._cancellationToken;
        _transitions = new GraphBudgetCounter(_effectiveLimits.MaxExaminedTransitions);
        _retained = new GraphBudgetCounter(_effectiveLimits.MaxRetainedSearchStates);
        _peakRetained = _effectiveLimits.MaxRetainedSearchStates is null
            ? -1
            : 0;

        _timeProvider = parent._timeProvider;
        Observations = parent.Observations;

        if (_effectiveLimits.MaxElapsedTime is { } elapsed)
        {
            _timeProvider ??= TimeProvider.System;
            var frequency = _timeProvider.TimestampFrequency;

            if (frequency <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(parent),
                    "The execution time provider must have a positive timestamp frequency.");
            }

            _elapsedLimitProduct = (Int128)elapsed.Ticks * frequency;
            _startedTimestamp = _timeProvider.GetTimestamp();
        }
    }

    /// <summary>Gets the optional current participant without changing ordinary execution ownership.</summary>
    internal GraphExecutionScope Current => Volatile.Read(ref Root._activeParticipant) ?? Root;

    internal GraphExecutionScope Root => _parent?.Root ?? this;

    /// <summary>Creates optional query accounting charged to the same enclosing execution and clock source.</summary>
    /// <remarks>
    /// Call at the first actual query capture, not description. Subsequent activations retain this
    /// account's elapsed origin and consumed work; intervening parent work belongs only to its parent.
    /// </remarks>
    internal GraphExecutionScope Restrict(
        GraphQueryOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        // WHY: This operation uses the stored execution token; there is no additional read-demand token to pass.
        // ReSharper disable once MethodSupportsCancellation
        Checkpoint();

        return new GraphExecutionScope(this, options);
    }

    /// <summary>Proves native execution ancestry while rejecting independently created executions.</summary>
    internal bool SharesExecution(
        GraphExecutionScope other
    ) => ReferenceEquals(Root, other.Root);

    /// <summary>Activates this account while new native owners capture its accounting handle.</summary>
    /// <remarks>Captured owners keep this handle for release even after activation ends.</remarks>
    internal IDisposable Activate()
    {
        if (_parent is null)
        {
            throw new InvalidOperationException("Only an explicitly restricted account can be activated.");
        }

        // WHY: This operation uses the stored execution token; there is no additional read-demand token to pass.
        // ReSharper disable once MethodSupportsCancellation
        Checkpoint();
        var root = Root;

        // WHY: Context operations may not overlap. Locking only the optional activation transition
        // preserves atomic stack ownership without adding locks to ordinary per-record accounting.
        lock (root)
        {
            var previous = root._activeParticipant;

            if (!ReferenceEquals(previous ?? root, _parent))
            {
                throw new InvalidOperationException("A restricted account requires its actual active parent.");
            }

            var activation = new Activation(root, previous, this);
            Volatile.Write(ref root._activeParticipant, this);

            return activation;
        }
    }

    private void RetainInParent(
        GraphExecutionScope parent,
        long count,
        GraphRetainedRole role
    )
    {
        if (!_retained.TryAcquire(count, out var acquired))
        {
            throw CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        try
        {
            parent.Retain(count, role);
        }
        catch
        {
            _retained.Release(count);

            throw;
        }

        if (acquired is { } retained)
        {
            ObserveRetainedPeak(retained);
        }
    }

    private static long? Remaining(
        long? own,
        long? parent
    ) => (own, parent) switch
    {
        (null, _) => parent,
        (_, null) => own,
        ({ } first, { } second) => Math.Min(first, second),
    };

    private sealed class Activation : IDisposable
    {
        private readonly GraphExecutionScope _participant;
        private readonly GraphExecutionScope? _previous;
        private readonly GraphExecutionScope _root;

        private bool _disposed;

        public Activation(
            GraphExecutionScope root,
            GraphExecutionScope? previous,
            GraphExecutionScope participant
        )
        {
            _root = root;
            _previous = previous;
            _participant = participant;
        }

        public void Dispose()
        {
            lock (_root)
            {
                if (_disposed)
                {
                    return;
                }

                if (!ReferenceEquals(_root._activeParticipant, _participant))
                {
                    throw new InvalidOperationException("Restricted accounts must leave in activation order.");
                }

                Volatile.Write(ref _root._activeParticipant, _previous);
                _disposed = true;
            }
        }
    }
}
