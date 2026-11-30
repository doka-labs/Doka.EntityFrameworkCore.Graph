namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds temporal facts to the actual structural session without replacing Core search semantics.</summary>
internal sealed class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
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

    private sealed class Cursor : IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>
    {
        private readonly TNodeKey _current;
        private readonly GraphTraversalDirection _direction;
        private readonly GraphExecutionScope _execution;
        private readonly IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> _originals;
        private readonly GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;

        public Cursor(
            GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> originals,
            TNodeKey current,
            GraphTraversalDirection direction,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _originals = originals;
            _current = current;
            _direction = direction;
            _execution = execution;
        }

        public async ValueTask<GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            using var structural = await _originals
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            if (structural is null)
            {
                return null;
            }

            var page = _originals.CurrentFeatures
                ?? throw new InvalidOperationException("A journey edge page has no original feature correspondence.");

            var roles = _owner.Roles(page.Source);
            using var projection = new ProjectionReservation(_execution, structural.Count * 3L);
            var availability = await _owner
                .Availability
                .PrepareAsync(page, roles, cancellationToken)
                .ConfigureAwait(false);

            _owner.Own(availability);
            var targets = await TargetsAsync(page, structural, cancellationToken)
                .ConfigureAwait(false);

            var durations = await DurationsAsync(page, cancellationToken)
                .ConfigureAwait(false);

            var output = new GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>(_execution, structural.Count);

            try
            {
                for (var index = 0; index < structural.Count; index++)
                {
                    var arc = structural[index];
                    var values = page.Rows[index].Values;
                    var constant = Value<TimeSpan>(roles, values, GraphRoleKind.DurationConstant)
                        ?? Value<TimeSpan>(roles, values, GraphRoleKind.DurationRead);

                    var rule = Value<GraphEdgeAvailabilityRule>(roles, values, GraphRoleKind.JourneyAvailabilityRule);
                    output.Append(
                        arc.Neighbor,
                        arc.EdgeKey,
                        arc.Kind,
                        arc.IsReversed,
                        arc.IsNodeAdmitted,
                        arc.IsEdgeAdmitted,
                        targets[index],
                        constant,
                        durations[index],
                        availability[index],
                        rule,
                        arc.ExaminationAlreadyCharged);
                }

                return output;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(output, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync() => _originals.DisposeAsync();

        private async ValueTask<GraphJourneyNodeFacts<TNodeKey>[]> TargetsAsync(
            IGraphFeaturePage<TNodeKey> edges,
            GraphEdgeBatch<TNodeKey, TEdgeKey> structural,
            CancellationToken cancellationToken
        )
        {
            var facts = new GraphJourneyNodeFacts<TNodeKey>[edges.Count];
            var found = new bool[edges.Count];
            var nodes = _owner._source.NodeSources;

            // WHY: Keep ordered index access to read endpoint targets in their frozen node-source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < nodes.Count; sourceIndex++)
            {
                var node = nodes[sourceIndex];
                var roles = _owner.Roles(node);
                using var cursor = _owner.Features.OpenTargets(edges, node, roles, _current, _direction);

                while (await cursor
                        .ReadAsync(128, cancellationToken)
                        .ConfigureAwait(false) is { } page)
                {
                    using (page)
                    {
                        var availability = await _owner
                            .Availability
                            .PrepareAsync(page, roles, cancellationToken)
                            .ConfigureAwait(false);

                        _owner.Own(availability);

                        for (var index = 0; index < page.Count; index++)
                        {
                            var row = page.Rows[index];
                            var ordinal = row.OwnerOrdinal;

                            if ((uint)ordinal >= (uint)facts.Length
                                || found[ordinal])
                            {
                                throw new GraphQueryException(
                                    GraphQueryFailureReason.SourceIdentityConflict,
                                    "A journey target requires one actual original node row per edge occurrence.");
                            }

                            var arc = structural[ordinal];
                            facts[ordinal] = Node(
                                new GraphNodeInspection<TNodeKey>(
                                    arc.Neighbor,
                                    arc.IsNodeAdmitted),
                                roles,
                                row.Values,
                                availability[index]);

                            found[ordinal] = true;
                        }
                    }
                }
            }

            if (found.Any(value => !value))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.EndpointIntegrityViolation,
                    "An original journey edge has no complete native target feature row.");
            }

            return facts;
        }

        private async ValueTask<IGraphDurationContributionSource?[]> DurationsAsync(
            IGraphFeaturePage<TNodeKey> edges,
            CancellationToken cancellationToken
        )
        {
            var result = new IGraphDurationContributionSource?[edges.Count];
            var role = edges.Source.Roles.FirstOrDefault(value => value.Kind is GraphRoleKind.DurationRead
                && (value.Flags & GraphRoleFlags.Multiple) != 0
                && StringComparer.Ordinal.Equals(value.Name, _owner._request.DurationName));

            if (role is null)
            {
                return result;
            }

            for (var index = 0; index < result.Length; index++)
            {
                var profile = new RawDurationSource(
                    _execution,
                    _owner._request.Read.Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks,
                    (role.Flags & GraphRoleFlags.RequireFifo) != 0);

                _owner.Own(profile);
                result[index] = profile;
            }

            var sources = _owner._request.Read.Binding.Descriptor.Sources;

            // WHY: Keep ordered index access to read configured duration sections in their frozen source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var source = sources[sourceIndex];

                if (source.Kind is not GraphSourceKind.DurationSection
                    || !StringComparer.Ordinal.Equals(source.OwnerPath, edges.Source.Path)
                    || !StringComparer.Ordinal.Equals(
                        GraphSourceScope.OwnerRole(source)
                            .Name,
                        role.Name))
                {
                    continue;
                }

                var roles = source
                    .Roles
                    .Where(value => value.Kind is GraphRoleKind.DurationStart
                        or GraphRoleKind.DurationEnd
                        or GraphRoleKind.DurationKind
                        or GraphRoleKind.DurationBase
                        or GraphRoleKind.DurationOrigin
                        or GraphRoleKind.DurationChange
                        or GraphRoleKind.DurationElapsed)
                    .ToArray();

                using var cursor = _owner.Features.OpenOwned(source, edges, roles);

                while (await cursor
                        .ReadAsync(128, cancellationToken)
                        .ConfigureAwait(false) is { } page)
                {
                    using (page)
                    {
                        for (var index = 0; index < page.Count; index++)
                        {
                            var row = page.Rows[index];
                            ((RawDurationSource)result[row.OwnerOrdinal]!).Append(roles, row.Values);
                        }
                    }
                }
            }

            return result;
        }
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

    /// <summary>Prepares only after admission and replaces raw scalars with the immutable Core profile.</summary>
    private sealed class RawDurationSource : IGraphDurationContributionSource, IDisposable
    {
        private readonly GraphExecutionScope _owner;
        private readonly GraphTimePolicy _policy;
        private readonly bool _requireFifo;

        private readonly List<RawSection> _rows;
        private bool _disposed;
        private GraphDurationProfile? _profile;
        private long _retained;

        public RawDurationSource(
            GraphExecutionScope owner,
            GraphTimePolicy policy,
            bool requireFifo
        )
        {
            _owner = owner;
            _policy = policy;
            _requireFifo = requireFifo;
            _rows = [];
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _rows.Clear();
            _rows.TrimExcess();
            _profile = null;
            _owner.Release(_retained);
            _retained = 0;
        }

        public ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            execution.Checkpoint(cancellationToken);

            if (!ReferenceEquals(_owner, execution))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A duration source cannot cross its actual journey execution.");
            }

            if (_profile is null)
            {
                Prepare(cancellationToken);
            }

            return new GraphDurationProfileSource(_profile!).OpenAsync(demand, execution, cancellationToken);
        }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal void Append(
            IReadOnlyList<GraphRoleDescriptor> roles,
            object?[] values
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var count = values.Length + 1L;
            _owner.Retain(count);
            _retained += count;
            _rows.Add(new RawSection(roles, values));
        }

        private void Prepare(
            CancellationToken cancellationToken
        )
        {
            var temporary = checked(_rows.Count * 3L + 1);
            _owner.Retain(temporary);

            try
            {
                var sections = new GraphDurationSection[_rows.Count];

                for (var index = 0; index < _rows.Count; index++)
                {
                    _owner.Checkpoint(cancellationToken);
                    sections[index] = GraphRelationalFeatureDecoding.DecodeSection(
                        _rows[index].Roles,
                        _rows[index].Values);
                }

                var profile = GraphDurationProfile.Create(sections, _policy, _requireFifo);
                _profile = profile;
                _rows.Clear();
                _rows.TrimExcess();
                _owner.Release(_retained + temporary - profile.Count);
                _retained = profile.Count;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Release(_owner, temporary, primary));

                throw;
            }
        }
    }
}
