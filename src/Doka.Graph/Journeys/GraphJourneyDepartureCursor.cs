namespace Doka.Graph;

/// <summary>Advances bounded temporal proofs and hands off complete integer families with one-use credits.</summary>
internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> : GraphJourneyWork<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly GraphJourneyRangeObligations _boundaries;
    private readonly IEqualityComparer<TNodeKey> _comparer;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphTraversalDirection _direction;
    private readonly List<GraphDurationContribution> _durations = [];
    private readonly GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> _edge;
    private readonly List<GraphJourneyTemporalRange> _edgeWindows = [];
    private readonly List<GraphJourneyTemporalRange> _nodeWindows = [];
    private readonly GraphJourneyRequest _request;
    private readonly GraphRules _rules;
    private readonly TNodeKey _target;
    private readonly List<GraphJourneyTemporalRange> _targetWindows = [];
    private readonly bool _translation;
    private bool _analysisCharged;
    private bool _attemptAvailable;
    private GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> _current;
    private GraphJourneyTickInterval _domain;
    private GraphJourneyTemporalCoverage _durationCoverage;
    private IGraphDurationContributionCursor? _durationCursor;
    private bool _durationReserved;
    private bool _durationStarted;
    private GraphJourneyTemporalCoverage _edgeCoverage;
    private IGraphJourneyAvailabilityCursor? _edgeCursor;
    private bool _edgeReserved;
    private GraphJourneyWindowEvidence _edgeWindow;
    private GraphDurationContribution _function;
    private bool _hasCurrent;
    private bool _nativeComplete;
    private GraphJourneyPriority _nativeMinimum;
    private GraphJourneyTemporalCoverage _nodeCoverage;
    private IGraphJourneyAvailabilityCursor? _nodeCursor;
    private bool _nodeReserved;
    private long? _pendingLast;
    private bool _piece;
    private bool _pieceCredit;
    private long _pieceLast;
    private long _position;
    private GraphJourneyTickInterval? _representable;
    private long _requiredEdgeProof;
    private GraphJourneyWindowEvidence _sourceWindow;
    private bool _started;
    private GraphJourneyTemporalCoverage _targetCoverage;
    private IGraphJourneyAvailabilityCursor? _targetCursor;
    private int _targetPosition;
    private bool _targetReserved;
    private long _targetSliceStart;
    private int _wideAnalyzedRows;
    private bool _wideCertified;
    private GraphJourneyBoundaryCandidate? _wideEnvelope;
    private GraphJourneyPriority? _wideLower;
    private GraphJourneyWideWork<TNodeKey, TEdgeKey>? _wideOutgoing;

    internal GraphJourneyDepartureCursor(
        GraphExecutionScope execution,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int parent,
        GraphJourneyPriority priority,
        in GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> edge,
        GraphJourneyRequest request,
        GraphRules rules,
        IEqualityComparer<TNodeKey> comparer,
        GraphTraversalDirection direction,
        TNodeKey target,
        GraphJourneyRangeObligations boundaries,
        GraphJourneyDiagnostics? diagnostics,
        bool translation
    ) : base(execution, state, parent, priority, GraphRetainedRole.DepartureWork)
    {
        _edge = edge;
        _request = request;
        _rules = rules;
        _comparer = comparer;
        _direction = direction;
        _target = target;
        _boundaries = boundaries;
        _diagnostics = diagnostics;
        _translation = translation;
    }

    private long NodeProof => State.Borrow(Parent)
        .Node.Availability is null
        ? GraphTickRange.MaximumExclusive
        : _nodeCoverage.ProvenUntilExclusive;

    private long EdgeProof => _edge.Availability is null
        ? GraphTickRange.MaximumExclusive
        : _edgeCoverage.ProvenUntilExclusive;

    private long DurationProof => _durationCoverage.ProvenUntilExclusive;

    private long TargetProof => _targetCoverage.ProvenUntilExclusive;

    internal ref readonly GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> Current => ref _current;

    private void UpdatePriority() => Priority = LowerAt(_position, _position);
}
