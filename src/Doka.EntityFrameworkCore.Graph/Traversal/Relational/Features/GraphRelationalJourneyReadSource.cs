namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds temporal facts to the actual structural session without replacing Core search semantics.</summary>
internal sealed partial class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly List<IDisposable> _payloads = [];
    private readonly GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly Dictionary<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> _roles = [];
    private readonly IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private GraphRelationalAvailabilityPreparation<TNodeKey>? _availability;
    private bool _disposed;
    private GraphExecutionScope? _execution;
    private IGraphFeatureReadSource<TNodeKey>? _features;
    private long _retained;

    internal GraphRelationalJourneyReadSource(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform
    )
        : this(request, new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request.Read, platform)) { }

    internal GraphRelationalJourneyReadSource(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey> source
    )
    {
        _request = request;
        _source = source;
    }

    private IGraphFeatureReadSource<TNodeKey> Features => _features
        ?? throw new InvalidOperationException("Journey feature projection requires its initialized session.");

    private GraphRelationalAvailabilityPreparation<TNodeKey> Availability => _availability
        ?? throw new InvalidOperationException("Journey availability requires its initialized session.");

    public GraphReference<TGraphKey> Graph => _source.Graph;
    public GraphRules Rules => _source.Rules;
    public IEqualityComparer<TNodeKey> NodeComparer => _source.NodeComparer;
    public IEqualityComparer<TEdgeKey> EdgeComparer => _source.EdgeComparer;

    public bool IsTimeTranslationInvariant => _request.Read.Binding.Descriptor.Sources.All(source =>
        source.Kind is not (GraphSourceKind.Window or GraphSourceKind.Recurrence)
        && source.Roles.All(role => !(role.Kind is GraphRoleKind.ValidityStart
                or GraphRoleKind.ValidityEnd
                or GraphRoleKind.ValidityPresence
                or GraphRoleKind.RecurrenceRead
            || (role.Kind is GraphRoleKind.DurationRead
                && (role.Flags & GraphRoleFlags.Multiple) != 0
                && StringComparer.Ordinal.Equals(role.Name, _request.DurationName)))));

    public ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.InspectNodeAsync(key, execution, cancellationToken);

    public ValueTask<IGraphEdgeCursor<TNodeKey, TEdgeKey>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

    public async ValueTask<GraphJourneyNodeFacts<TNodeKey>> InspectJourneyNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var inspection = await _source
            .InspectNodeAsync(key, execution, cancellationToken)
            .ConfigureAwait(false);

        if (!inspection.Exists)
        {
            return default;
        }

        Initialize(execution, cancellationToken);

        // WHY: The incident layout proves the inspected principal has no transfer,
        // waiting or availability fields. There is no second node payload to fetch.
        if (_incident is not null)
        {
            return new GraphJourneyNodeFacts<TNodeKey>(inspection);
        }

        var nodes = _source.NodeSources;

        // WHY: Keep ordered index access to inspect configured journey nodes in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            var roles = Roles(node);
            using var cursor = Features.OpenNode(inspection.CanonicalKey, node, roles);
            using var page = await cursor
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null)
            {
                continue;
            }

            if (page.Count != 1)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SourceIdentityConflict,
                    "A journey node resolves to multiple original feature rows.");
            }

            var availability = await Availability
                .PrepareAsync(page, roles, cancellationToken)
                .ConfigureAwait(false);

            Own(availability);

            return Node(inspection, roles, page.Rows[0].Values, availability[0]);
        }

        throw new GraphQueryException(
            GraphQueryFailureReason.SessionChanged,
            "An inspected journey node lost its original feature row.");
    }

    public async ValueTask<IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>> OpenJourneyEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        Initialize(execution, cancellationToken);
        if (_incident is not null
            && direction is GraphTraversalDirection.Forward
            && await ReadIncidentAsync(canonicalNode, execution, cancellationToken)
                .ConfigureAwait(false) is { } result)
        {
            return result;
        }

        var cursor = await _source
            .OpenFeatureEdgesAsync(
                canonicalNode,
                direction,
                Roles,
                execution,
                cancellationToken)
            .ConfigureAwait(false);

        return new Cursor(this, cursor, canonicalNode, direction, execution);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _payloads.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_payloads[index], failure);
        }

        _payloads.Clear();
        _profiles?.Clear();
        failure = GraphReadCleanup.Capture(_availability, failure);
        _availability = null;
        _features = null;
        _roles.Clear();

        if (_execution is { } execution)
        {
            failure = GraphReadCleanup.Release(execution, _retained, failure);
            _retained = 0;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(_source, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    private void Initialize(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_execution is not null
            && !ReferenceEquals(_execution, execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A journey source cannot cross logical execution scopes.");
        }

        if (!_incidentChecked)
        {
            _incidentChecked = true;
            _incident = TryBindIncident(execution);
        }

        _execution = execution;
        _features ??= _source.Features(execution, cancellationToken);
        _availability ??= new GraphRelationalAvailabilityPreparation<TNodeKey>(
            _request.Read.Binding.Descriptor,
            Features,
            execution);
    }

    private IReadOnlyList<GraphRoleDescriptor> Roles(
        GraphSourceDescriptor source
    )
    {
        if (_roles.TryGetValue(source, out var roles))
        {
            return roles;
        }

        roles = source
            .Roles
            .Where(role =>
                role.Kind is GraphRoleKind.MinimumTransfer
                    or GraphRoleKind.MaximumWait
                    or GraphRoleKind.JourneyAvailabilityRule
                    or GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityEnd
                || (role.Kind is GraphRoleKind.ValidityPresence && (role.Flags & GraphRoleFlags.Multiple) == 0)
                || (role.Kind is GraphRoleKind.DurationConstant or GraphRoleKind.DurationRead
                    && (role.Flags & GraphRoleFlags.Multiple) == 0
                    && StringComparer.Ordinal.Equals(role.Name, _request.DurationName)))
            .ToArray();

        _roles.Add(source, roles);

        return roles;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static GraphJourneyNodeFacts<TNodeKey> Node(
        GraphNodeInspection<TNodeKey> inspection,
        IReadOnlyList<GraphRoleDescriptor> roles,
        object?[] values,
        IGraphJourneyAvailabilitySource? availability
    ) => new(
        inspection,
        availability,
        Value<TimeSpan>(roles, values, GraphRoleKind.MinimumTransfer),
        Value<TimeSpan>(roles, values, GraphRoleKind.MaximumWait));

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static TValue? Value<TValue>(
        IReadOnlyList<GraphRoleDescriptor> roles,
        object?[] values,
        GraphRoleKind kind
    )
        where TValue : struct
    {
        var index = GraphRelationalFeatureDecoding.Find(roles, kind);

        return index < 0 || values[index] is null
            ? null
            : (TValue)values[index]!;
    }

    private void Own(
        IDisposable payload
    )
    {
        try
        {
            Retain(1);
            _payloads.Add(payload);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(payload, primary));

            throw;
        }
    }

    private void Retain(
        long count
    )
    {
        var execution = _execution ?? throw new InvalidOperationException("No journey execution owns this payload.");
        execution.Retain(count);
        _retained = checked(_retained + count);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record RawSection(
        IReadOnlyList<GraphRoleDescriptor> Roles,
        object?[] Values
    );

    private sealed class ProjectionReservation : IDisposable
    {
        private readonly long _count;
        private readonly GraphExecutionScope _execution;

        internal ProjectionReservation(
            GraphExecutionScope execution,
            long count
        )
        {
            execution.Retain(count);
            _execution = execution;
            _count = count;
        }

        public void Dispose() => _execution.Release(_count);
    }
}
