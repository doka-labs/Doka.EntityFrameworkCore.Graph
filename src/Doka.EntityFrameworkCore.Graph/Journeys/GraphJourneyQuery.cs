namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns immutable journey selections under the original borrowed context and shared read view.</summary>
/// <typeparam name="TGraphKey">The graph key.</typeparam>
/// <typeparam name="TNodeKey">The node key.</typeparam>
/// <typeparam name="TEdgeKey">The original edge key.</typeparam>
public sealed class GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphDurations _durations;
    private readonly GraphScope<TGraphKey, TNodeKey, TEdgeKey> _scope;
    private readonly Selection _selection;
    private readonly TNodeKey _source;
    private readonly TNodeKey _target;

    internal GraphJourneyQuery(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey source,
        TNodeKey target,
        GraphDurations durations,
        GraphEdgeAvailabilityRule availability,
        JourneyWaiting waiting
    ) : this(
        scope,
        source,
        target,
        durations,
        new Selection
        {
            EdgeRule = availability,
            WaitMode = waiting.Mode,
            MaximumWaitPerVisit = waiting.MaximumPerStop,
            MaximumTotalWait = waiting.MaximumTotal,
        }) { }

    private GraphJourneyQuery(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey source,
        TNodeKey target,
        GraphDurations durations,
        Selection selection
    )
    {
        _scope = scope;
        _source = source;
        _target = target;
        _durations = durations;
        _selection = selection;
    }

    /// <summary>Requires the first actual departure to equal the supplied readiness instant.</summary>
    /// <param name="instant">An input interpreted once by the mapped time policy, retaining all ticks.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> DepartAt(
        DateTime instant
    ) =>
        Copy(
            _selection with
            {
                ReferenceUtc = Utc(instant),
                StartMode = GraphJourneyStartMode.Exact,
            });

    /// <summary>Allows the first actual departure at or after the supplied readiness instant.</summary>
    /// <param name="instant">An input interpreted once by the mapped time policy, retaining all ticks.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> DepartNoEarlierThan(
        DateTime instant
    ) =>
        Copy(
            _selection with
            {
                ReferenceUtc = Utc(instant),
                StartMode = GraphJourneyStartMode.AtOrAfter,
            });

    /// <summary>Selects intermediate waiting independently of initial delay and optional wait limits.</summary>
    /// <param name="mode">Whether intermediate waiting is permitted.</param>
    /// <param name="maximumWaitPerVisit">An optional inclusive limit for each visit.</param>
    /// <param name="maximumTotalWait">An independent optional inclusive cumulative waiting limit.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> Waiting(
        GraphJourneyWaitMode mode,
        TimeSpan? maximumWaitPerVisit = null,
        TimeSpan? maximumTotalWait = null
    )
    {
        _ = new GraphJourneyRequest(
            DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            GraphJourneyStartMode.Exact,
            mode,
            GraphJourneyObjective.Existence,
            maximumWaitPerVisit,
            maximumTotalWait);

        return Copy(
            _selection with
            {
                WaitMode = mode,
                MaximumWaitPerVisit = maximumWaitPerVisit,
                MaximumTotalWait = maximumTotalWait,
            });
    }

    /// <summary>Selects an optional inclusive bound on the first actual departure.</summary>
    /// <param name="instant">The bound, or null to remove it.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> FirstDepartureNoLaterThan(
        DateTime? instant
    ) =>
        Copy(
            _selection with
            {
                LatestDepartureUtc = instant is { } value
                    ? Utc(value)
                    : null,
            });

    /// <summary>Selects an independent optional inclusive final arrival bound.</summary>
    /// <param name="instant">The bound, or null to remove it.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> ArrivalNoLaterThan(
        DateTime? instant
    ) =>
        Copy(
            _selection with
            {
                LatestArrivalUtc = instant is { } value
                    ? Utc(value)
                    : null,
            });

    /// <summary>Selects departure-only or throughout availability when no mapped edge overrides it.</summary>
    /// <param name="rule">The default edge rule.</param>
    /// <returns>A new query description.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> EdgeAvailability(
        GraphEdgeAvailabilityRule rule
    )
    {
        _ = new GraphJourneyRequest(
            DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Existence,
            edgeAvailabilityRule: rule);

        return Copy(_selection with { EdgeRule = rule });
    }

    /// <summary>Proves temporal reachability without requiring a timed witness.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The complete existence proof.</returns>
    public async Task<bool> ExistsAsync(
        CancellationToken cancellationToken
    ) =>
        (await ExecuteAsync(GraphJourneyObjective.Existence, cancellationToken)
            .ConfigureAwait(false)).Exists;

    /// <summary>Returns one admissible timed journey or a proved absence.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The stable Core result.</returns>
    public Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> FindAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphJourneyObjective.Any, cancellationToken);

    /// <summary>Minimizes arrival time, then original edge count.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The stable Core result.</returns>
    public Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> EarliestArrivalAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphJourneyObjective.EarliestArrival, cancellationToken);

    /// <summary>Minimizes arrival minus first actual departure, then original edge count.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The stable Core result.</returns>
    public Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> FastestAsync(
        CancellationToken cancellationToken
    ) => ExecuteAsync(GraphJourneyObjective.Fastest, cancellationToken);

    /// <summary>Explores existence, preserving an explicitly incomplete proof.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The Core exploration result.</returns>
    public Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreExistsAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphJourneyObjective.Existence, cancellationToken);

    /// <summary>Explores an admissible witness with the same effective host budgets.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The Core exploration result.</returns>
    public Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreFindAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphJourneyObjective.Any, cancellationToken);

    /// <summary>Explores earliest arrival while preserving any incomplete stop.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The Core exploration result.</returns>
    public Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreEarliestArrivalAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphJourneyObjective.EarliestArrival, cancellationToken);

    /// <summary>Explores minimum travel duration while preserving any incomplete stop.</summary>
    /// <param name="cancellationToken">The operation cancellation signal.</param>
    /// <returns>The Core exploration result.</returns>
    public Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreFastestAsync(
        CancellationToken cancellationToken
    ) => ExploreAsync(GraphJourneyObjective.Fastest, cancellationToken);

    /// <summary>Inspects the same complete request consumed by the selected terminal without data IO.</summary>
    /// <param name="objective">The temporal objective.</param>
    /// <param name="exploratory">Whether to inspect the exploratory terminal.</param>
    /// <returns>The complete support status and conditional requirements.</returns>
    public GraphSupport InspectSupport(
        GraphJourneyObjective objective,
        bool exploratory = false
    )
    {
        GraphJourneyRequest.ValidateObjective(objective);
        var request = Request(objective, exploratory);

        return request
            .Read
            .Binding
            .ResolveExecutor()
            .QualifyJourney(request);
    }

    private Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
        GraphJourneyObjective objective,
        CancellationToken token
    )
    {
        var request = Request(objective, false);

        return request
            .Read
            .Binding
            .ResolveExecutor()
            .JourneyAsync(request, token);
    }

    private Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreAsync(
        GraphJourneyObjective objective,
        CancellationToken token
    )
    {
        var request = Request(objective, true);

        return request
            .Read
            .Binding
            .ResolveExecutor()
            .ExploreJourneyAsync(request, token);
    }

    private GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> Request(
        GraphJourneyObjective objective,
        bool exploratory
    )
    {
        var instant = _selection.ReferenceUtc
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Select an exact or no-earlier journey departure before inspecting or executing a terminal.");

        var read = _scope.CaptureReadRequest();
        var semantics = new GraphJourneyRequest(
            instant,
            _selection.StartMode,
            _selection.WaitMode,
            objective,
            _selection.MaximumWaitPerVisit,
            _selection.MaximumTotalWait,
            _selection.LatestDepartureUtc,
            _selection.LatestArrivalUtc,
            _selection.EdgeRule);

        return new GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey>(
            read,
            _source,
            _target,
            _durations.Name,
            semantics,
            exploratory);
    }

    private DateTime Utc(
        DateTime value
    )
    {
        _scope.Binding.Validate();

        return (_scope.Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks).ToUtc(value);
    }

    private GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> Copy(
        Selection selection
    )
    {
        _scope.Binding.Validate();

        return new GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey>(_scope, _source, _target, _durations, selection);
    }

    private sealed record Selection
    {
        internal DateTime? ReferenceUtc { get; init; }
        internal GraphJourneyStartMode StartMode { get; init; } = GraphJourneyStartMode.Exact;
        internal GraphJourneyWaitMode WaitMode { get; init; }
        internal TimeSpan? MaximumWaitPerVisit { get; init; }
        internal TimeSpan? MaximumTotalWait { get; init; }
        internal DateTime? LatestDepartureUtc { get; init; }
        internal DateTime? LatestArrivalUtc { get; init; }
        internal GraphEdgeAvailabilityRule EdgeRule { get; init; }
    }
}
