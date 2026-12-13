namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
            GraphRelationalAvailabilityPreparation<TNodeKey>.AvailabilityPage availability;
            GraphJourneyNodeFacts<TNodeKey>[] targets;
            IGraphDurationContributionSource?[]? durations;

            // WHY: Revisit the structural cursor for admission and work accounting. Only immutable facts from
            // the same ordered originals in this read session can serve another arrival at the same node.
            if (structural.Count > 0
                && _owner._profiles?.TryGetValue(_current, out var cached) is true
                && cached.Matches(page, structural, _direction, _owner.NodeComparer))
            {
                availability = cached.Availability;
                targets = cached.Targets;
                durations = cached.Durations;
            }
            else
            {
                availability = await _owner
                    .Availability
                    .PrepareAsync(page, roles, cancellationToken)
                    .ConfigureAwait(false);

                _owner.Own(availability);
                targets = await TargetsAsync(page, structural, cancellationToken)
                    .ConfigureAwait(false);

                durations = await DurationsAsync(page, cancellationToken)
                    .ConfigureAwait(false);

                if (durations is [not null, ..]
                    && _execution.RemainingRetainedRecords is null)
                {
                    _owner.Remember(
                        page,
                        _current,
                        _direction,
                        availability,
                        targets,
                        durations);
                }
            }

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
                        durations?[index],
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

        private async ValueTask<IGraphDurationContributionSource?[]?> DurationsAsync(
            IGraphFeaturePage<TNodeKey> edges,
            CancellationToken cancellationToken
        )
        {
            var role = edges.Source.Roles.FirstOrDefault(value => value.Kind is GraphRoleKind.DurationRead
                && (value.Flags & GraphRoleFlags.Multiple) != 0
                && StringComparer.Ordinal.Equals(value.Name, _owner._request.DurationName));

            if (role is null)
            {
                return null;
            }

            var result = new IGraphDurationContributionSource?[edges.Count];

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
}
