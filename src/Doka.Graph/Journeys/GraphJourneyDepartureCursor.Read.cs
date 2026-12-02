namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
{
    /// <summary>Transfers the separately counted fixed-family owner to the agenda publisher exactly once.</summary>
    internal GraphJourneyWideWork<TNodeKey, TEdgeKey> TakeWide()
    {
        var work = _wideOutgoing ?? throw new InvalidOperationException("No wide-family handoff is pending.");
        _wideOutgoing = null;

        return work;
    }

    /// <summary>Transfers the already-paid attempt without giving later families another copy.</summary>
    internal Exception? ConsumeCurrent(
        Exception? primary
    )
    {
        if (_hasCurrent)
        {
            _hasCurrent = false;
            _current = default;
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, 1, 0);
            var failure = GraphReadCleanup.Release(Execution, 1, primary, GraphRetainedRole.SelectedInterval);
            NoteCleanupFailure(!ReferenceEquals(primary, failure));

            return failure;
        }

        return primary;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal async ValueTask<GraphJourneyDepartureProgress> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        if (_hasCurrent || _wideOutgoing is not null)
        {
            throw new InvalidOperationException("The previous departure handoff has not transferred ownership.");
        }

        Execution.Checkpoint(cancellationToken);

        if (!_started
            && !InitializeDepartureDomain())
        {
            return GraphJourneyDepartureProgress.Completed;
        }

        while (_position <= _domain.Last)
        {
            Execution.Checkpoint(cancellationToken);

            if (_piece)
            {
                if (ShouldReleaseWide())
                {
                    return ReleaseWide();
                }

                if (!_nativeComplete)
                {
                    var result = await ReadTargetAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (result is not GraphJourneyDepartureProgress.Completed)
                    {
                        return result;
                    }

                    _nativeComplete = true;
                    UpdatePiecePriority();

                    // WHY: The old family must become its own counted owner before these mutable fields advance.
                    if (_wideLower is not null)
                    {
                        ClearWindows(_targetWindows);

                        return ReleaseWide();
                    }
                }

                FinishPiece();

                continue;
            }

            if (NodeProof <= _position)
            {
                await ReadNodeAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            if (EdgeProof <= _position)
            {
                await ReadEdgeAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            var safe = Math.Min(NodeProof, EdgeProof);

            if (!TryAvailable(safe, out var source, out var available))
            {
                continue;
            }

            EnsureDurationSelection();

            if (DurationProof <= _position)
            {
                await ReadDurationAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            safe = Math.Min(safe, DurationProof);

            if (!PreparePiece(source, available, safe))
            {
                await ExtendEdgeProofAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: A prepared piece and a later independent target-domain frame are separate bounded turns.
            return GraphJourneyDepartureProgress.Pending;
        }

        return GraphJourneyDepartureProgress.Completed;
    }

    private void FinishPiece()
    {
        ClearWindows(_targetWindows);
        _position = _pieceLast + 1;
        _piece = false;
        UpdatePriority();
        RetireExpired();
    }

    /// <summary>
    /// Finds node and edge evidence covering the position; otherwise advances it to the next candidate.
    /// </summary>
    private bool TryAvailable(
        long safe,
        out GraphJourneyWindowEvidence source,
        out GraphJourneyWindowEvidence available
    )
    {
        source = default;
        available = default;
        var node = State.Borrow(Parent)
            .Node.Availability is null
            ? Unbounded()
            : Covering(
                _nodeWindows,
                State.Borrow(Parent)
                    .IsInitial
                    ? _position
                    : State.Borrow(Parent)
                        .Arrival,
                new GraphTickRange(_nodeCoverage.Requested.StartInclusive, NodeProof));

        var edge = _edge.Availability is null
            ? Unbounded()
            : Covering(
                _edgeWindows,
                _position,
                new GraphTickRange(_edgeCoverage.Requested.StartInclusive, EdgeProof));

        if (node is not { } nodeEvidence
            || !Contains(nodeEvidence.Known, _position)
            || edge is not { } edgeEvidence)
        {
            var next = safe;

            if (State.Borrow(Parent)
                    .IsInitial
                && node is null)
            {
                next = Math.Min(next, NextStart(_nodeWindows, _position, safe));
            }

            if (edge is null)
            {
                next = Math.Min(next, NextStart(_edgeWindows, _position, safe));
            }

            _position = Math.Max(_position + 1, next);
            UpdatePriority();
            RetireExpired();

            return false;
        }

        source = nodeEvidence;
        available = edgeEvidence;

        return true;
    }
}
