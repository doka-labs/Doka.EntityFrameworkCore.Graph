namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns a detached wide family and its parent while ordinary/future work advances.</summary>
internal sealed class GraphJourneyWideWork<TNodeKey, TEdgeKey> : GraphJourneyWork<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly IGraphJourneyAvailabilitySource _availability;
    private readonly GraphJourneyRangeObligations _boundaries;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphJourneyBoundaryFamily _family;
    private readonly GraphJourneyRequest _request;
    private bool _creditAvailable;
    private GraphJourneyBoundaryCandidate? _minimum;
    private int _position;
    private GraphJourneyTargetTail? _tail;
    private bool _tailReserved;

    internal GraphJourneyWideWork(
        GraphExecutionScope execution,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int parent,
        GraphJourneyPriority priority,
        in GraphJourneyBoundaryFamily family,
        GraphJourneyRequest request,
        IGraphJourneyAvailabilitySource availability,
        GraphJourneyRangeObligations boundaries,
        GraphJourneyDiagnostics? diagnostics,
        bool creditAvailable
    ) : base(execution, state, parent, priority)
    {
        _family = family;
        _request = request;
        _availability = availability;
        _boundaries = boundaries;
        _diagnostics = diagnostics;
        _creditAvailable = creditAvailable;
    }

    internal override bool IsBoundaryWork => true;

    /// <summary>Performs one source batch or charged domain frame under the original pending bound.</summary>
    internal async ValueTask<bool> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        Execution.Checkpoint(cancellationToken);

        if (_tail is null)
        {
            Execution.Retain(1, GraphRetainedRole.TailProofOwner);
            _tailReserved = true;
            _tail = new GraphJourneyTargetTail(_availability, Execution, _diagnostics);
        }

        if (!_tail.IsComplete)
        {
            await _tail
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            return true;
        }

        if (!_tail.HasCompleteGlobalTailProof)
        {
            var original = GraphJourneyBoundaryAnalysis.Minimum(
                in State.Borrow(Parent),
                _request,
                in _family,
                observations: Execution.Observations);

            await PublishAsync(original, cancellationToken)
                .ConfigureAwait(false);

            return false;
        }

        if (_position < _tail.Windows.Length)
        {
            AnalyzeOne();

            return true;
        }

        await PublishAsync(_minimum, cancellationToken)
            .ConfigureAwait(false);

        return false;
    }

    private void AnalyzeOne()
    {
        if (_creditAvailable)
        {
            _creditAvailable = false;
        }
        else
        {
            Execution.AcquireTransition();
        }

        var domain = _tail!.Windows[_position++];
        _minimum = GraphJourneyBoundaryAnalysis.Least(
            _minimum,
            GraphJourneyBoundaryAnalysis.Minimum(
                in State.Borrow(Parent),
                _request,
                in _family,
                domain,
                Execution.Observations));
    }

    /// <summary>Completes tail cleanup before publishing a still-requested boundary obligation.</summary>
    private async Task PublishAsync(
        GraphJourneyBoundaryCandidate? minimum,
        CancellationToken cancellationToken
    )
    {
        GraphReadCleanup.Throw(
            await CloseTailAsync(null)
                .ConfigureAwait(false));

        // WHY: Tail cleanup is mandatory even after cancellation; publishing another search
        // obligation is ordinary work and must observe the caller again after the await.
        Execution.Checkpoint(cancellationToken);

        if (minimum is { } candidate)
        {
            _boundaries.Add(candidate.Priority, candidate.Duration);
        }
    }

    private async ValueTask<Exception?> CloseTailAsync(
        Exception? primary
    )
    {
        var tail = _tail;
        _tail = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(tail, primary)
            .ConfigureAwait(false);

        if (_tailReserved)
        {
            _tailReserved = false;
            failure = GraphReadCleanup.Release(Execution, 1, failure, GraphRetainedRole.TailProofOwner);
        }

        NoteCleanupFailure((tail?.CleanupFailed ?? false) || !ReferenceEquals(primary, failure));

        return failure;
    }

    protected override ValueTask<Exception?> CloseAsync(
        Exception? primary
    ) => CloseTailAsync(primary);
}
