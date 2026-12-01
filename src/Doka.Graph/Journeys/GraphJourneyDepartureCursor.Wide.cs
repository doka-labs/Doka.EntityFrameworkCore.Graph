namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
{
    private bool ShouldReleaseWide()
    {
        if (_wideLower is not { } wide)
        {
            return false;
        }

        if (_nativeComplete)
        {
            return true;
        }

        if (_targetCoverage.HasCompleteGlobalTailProof
            && _targetCursor is null
            && !_targetReserved
            && _wideAnalyzedRows < _targetWindows.Count)
        {
            // WHY: Already-delivered complete ordinary proof is analyzed one frame per turn;
            // reopening a dedicated tail would duplicate IO and lose the available fused frame.
            return false;
        }

        if (_request.Objective is GraphJourneyObjective.Any or GraphJourneyObjective.Existence)
        {
            return false;
        }

        var future = FutureMinimum();
        var native = RemainingNativeMinimum();

        return (native is null || wide.CompareTo(native.Value) < 0)
            && (future is null || wide.CompareTo(future.Value) < 0);
    }

    private GraphJourneyDepartureProgress ReleaseWide()
    {
        if (_wideLower is not { } priority)
        {
            throw new InvalidOperationException("The fixed wide family is missing.");
        }

        if (_wideCertified)
        {
            PublishBoundary(_wideEnvelope);
            _wideLower = null;
            UpdatePiecePriority();

            return GraphJourneyDepartureProgress.Pending;
        }

        var family = BoundaryFamily();
        var credit = _pieceCredit;
        _pieceCredit = false;
        _wideOutgoing = new GraphJourneyWideWork<TNodeKey, TEdgeKey>(
            Execution,
            State,
            Parent,
            priority,
            in family,
            _request,
            _edge.Target.Availability!,
            _boundaries,
            _diagnostics,
            credit);

        _wideLower = null;
        UpdatePiecePriority();

        return GraphJourneyDepartureProgress.Wide;
    }

    private void AnalyzeWideEnvelope(
        int index,
        GraphJourneyTemporalRange domain
    )
    {
        if (_wideLower is null
            || index < _wideAnalyzedRows)
        {
            return;
        }

        var family = BoundaryFamily();
        _wideEnvelope = GraphJourneyBoundaryAnalysis.Least(
            _wideEnvelope,
            GraphJourneyBoundaryAnalysis.Minimum(
                in State.Borrow(Parent),
                _request,
                in family,
                domain,
                Execution.Observations));

        _wideAnalyzedRows = index + 1;
    }

    private void CompleteOrdinaryCertificate()
    {
        if (_wideLower is null
            || _wideAnalyzedRows != _targetWindows.Count
            || !_targetCoverage.HasCompleteGlobalTailProof
            || _targetCursor is not null
            || _targetReserved)
        {
            return;
        }

        // WHY: The certificate covers every undisclosed future at/after its real requested end E.
        // E need not be K. This only excludes wide candidates; positive admission still uses Known.
        _wideCertified = true;
        _wideLower = _wideEnvelope?.Priority;
    }
}
