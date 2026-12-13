namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    private const int IncidentLimit = 128;
    private IncidentLayout? _incident;
    private bool _incidentChecked;

    /// <summary>Combines one complete outgoing list, its principal checks and its scalar time facts.</summary>
    private IncidentLayout? TryBindIncident(
        GraphExecutionScope execution
    )
    {
        var request = _request.Read;
        var binding = request.Binding;

        if (_request.Exploratory
            || execution is not { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null }
            || !GraphPathLayout.Supports(request, _source)
            || Roles(_source.NodeSources[0])
                .Count
            != 0
            || binding.Descriptor.Sources.Any(source =>
                source.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence))
        {
            return null;
        }

        var edge = _source.EdgeSources[0];
        var roles = Roles(edge);
        var duration = roles.FirstOrDefault(role => role.Kind is GraphRoleKind.DurationRead);
        var start = roles.FirstOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var end = roles.FirstOrDefault(role => role.Kind is GraphRoleKind.ValidityEnd);

        // WHY: Arbitrary expressions can run Host code. Only total conversion of mapped ticks
        // and direct interval columns may be read before the ordinary page boundary.
        if (duration?.Expression is not { Body: MethodCallExpression call } expression
            || call.Method.DeclaringType != typeof(TimeSpan)
            || call.Method.Name != nameof(TimeSpan.FromTicks)
            || call.Arguments is not [MemberExpression member]
            || member.Expression != expression.Parameters[0]
            || edge.Metadata.FindProperty(member.Member) is not { ClrType: var type } ticks
            || type != typeof(long)
            || ticks.GetRelationalTypeMapping()
                .Converter is not null
            || roles.Count
            != (start is null
                ? 1
                : 3)
            || start is null != end is null
            || (start is not null && (!DirectBoundary(start) || !DirectBoundary(end!))))
        {
            return null;
        }

        var node = _source.NodeSources[0];

        return new IncidentLayout(
            GraphRelationalSourceQuery.Root(binding.Context, node, binding.GraphInstance),
            node.Key!.Properties[0].Metadata,
            GraphRelationalSourceQuery.Root(binding.Context, edge, binding.GraphInstance),
            edge.SourceKey!.Properties[0].Metadata,
            edge.TargetKey!.Properties[0].Metadata,
            ticks,
            start,
            end);
    }

    private static bool DirectBoundary(
        GraphRoleDescriptor role
    ) => GraphRelationalIntervalPredicate.DirectBoundary(role)
        && role
            .Properties[0]
            .Metadata
            .GetRelationalTypeMapping()
            .Converter is null;

    private async ValueTask<IncidentCursor?> ReadIncidentAsync(
        TNodeKey current,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        _source.ValidatePathWindow(execution, cancellationToken);
        var layout = _incident!;
        using var rows = await GraphRelationalRows<IncidentRow>
            .ReadAsync(
                layout.Query(current),
                execution,
                IncidentLimit + 1,
                cancellationToken)
            .ConfigureAwait(false);

        _source.ValidatePathWindow(execution, cancellationToken);

        if (rows is null
            || rows.Count > IncidentLimit)
        {
            // WHY: Never publish a partial list or reuse transition credit across two sources.
            _incident = null;

            return null;
        }

        var batch = new GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>(execution, rows.Count);

        try
        {
            var key = GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor;
            var policy = _request.Read.Binding.Descriptor.TimePolicy;

            for (var index = 0; index < rows.Count; index++)
            {
                execution.AcquireTransition();
                var row = rows[index];

                if (!row.Exists)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.EndpointIntegrityViolation,
                        "A stored edge has no required scoped participating endpoint.");
                }

                var availability = layout.Start is null
                    ? null
                    : new GraphWindowSetAvailabilitySource(
                        GraphWindowSet.Create(
                            [GraphRelationalFeatureDecoding.DecodeWindow(row.Start, row.End)],
                            policy));

                batch.Append(
                    row.Neighbor,
                    key(current, row.Neighbor, EdgeKind.Directed),
                    EdgeKind.Directed,
                    false,
                    true,
                    true,
                    new GraphJourneyNodeFacts<TNodeKey>(new GraphNodeInspection<TNodeKey>(row.Neighbor)),
                    TimeSpan.FromTicks(row.Ticks),
                    availability: availability,
                    examinationAlreadyCharged: true);
            }

            return new IncidentCursor(this, execution, batch);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

            throw;
        }
    }

    private readonly record struct IncidentRow(
        TNodeKey Neighbor,
        bool Exists,
        long Ticks,
        DateTime? Start,
        DateTime? End
    );

    private sealed record IncidentLayout(
        IQueryable Nodes,
        IProperty Key,
        IQueryable Edges,
        IProperty Origin,
        IProperty Destination,
        IProperty Ticks,
        GraphRoleDescriptor? Start,
        GraphRoleDescriptor? End
    )
    {
        internal IQueryable<IncidentRow> Query(
            TNodeKey current
        )
        {
            var row = Expression.Parameter(Edges.ElementType, "journeyEdge");
            var principal = Expression.Parameter(Nodes.ElementType, "journeyNode");
            var neighbor = GraphRelationalProjection.Property(row, Destination);
            var match = Expression.Equal(GraphRelationalProjection.Property(principal, Key), neighbor);
            var filter = Expression.Equal(
                GraphRelationalProjection.Property(row, Origin),
                GraphRelationalProjection.Parameter(current, typeof(TNodeKey)));

            var selected = GraphRelationalSourceQuery.Where(Edges, Expression.Lambda(filter, row));
            var ordered = GraphRelationalSourceQuery.Ordered(selected, [Destination]);
            var projection = Expression.New(
                typeof(IncidentRow)
                    .GetConstructors()
                    .Single(),
                neighbor,
                GraphRelationalSourceQuery.Any(Nodes, Expression.Lambda(match, principal)),
                GraphRelationalProjection.Property(row, Ticks),
                Boundary(Start),
                Boundary(End));

            return GraphRelationalSourceQuery.Select<IncidentRow>(ordered, Expression.Lambda(projection, row));

            Expression Boundary(
                GraphRoleDescriptor? role
            ) => role is null
                ? Expression.Default(typeof(DateTime?))
                : Expression.Convert(GraphRelationalFeatureProjection.Read(role, row), typeof(DateTime?));
        }
    }

    private sealed class IncidentCursor : IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>? _batch;

        internal IncidentCursor(
            GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            GraphExecutionScope execution,
            GraphJourneyEdgeBatch<TNodeKey, TEdgeKey> batch
        )
        {
            _owner = owner;
            _execution = execution;
            _batch = batch;
        }

        public ValueTask<GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _owner._source.ValidatePathWindow(_execution, cancellationToken);
            var batch = _batch;
            _batch = null;

            return ValueTask.FromResult(batch);
        }

        public ValueTask DisposeAsync()
        {
            _batch?.Dispose();
            _batch = null;

            return ValueTask.CompletedTask;
        }
    }
}
