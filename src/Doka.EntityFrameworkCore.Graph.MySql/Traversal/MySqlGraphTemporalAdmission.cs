namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stores exact temporal admission as native identities under the existing operation owner.</summary>
internal sealed class MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphKeyDescriptor? _edgeKey;
    private readonly bool _needsEdges;
    private readonly GraphKeyDescriptor _nodeKey;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly HashSet<GraphSourceDescriptor> _restricted = [];
    private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly MySqlGraphSetTable _tables;
    private string _edges = null!;
    private string? _nodes;

    private MySqlGraphTemporalAdmission(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session
    )
    {
        _request = request;
        _source = source;
        _tables = new MySqlGraphSetTable(session, request.Binding.GraphInstance);
        _nodeKey = source.Identity.Nodes[0].Key!;
        _edgeKey = request.Binding.Descriptor.IsMultigraph && source.EdgeSources.Count != 0
            ? source.EdgeSources[0].Key
            : null;

        _needsEdges = !request.MembershipOnly
            && request is not GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey>
            {
                Kind: GraphSetKind.Nodes,
            };

        foreach (var owner in source.Identity.Nodes.Concat(source.EdgeSources))
        {
            if (owner.Roles.Any(role => role.Kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityPresence)
                || request.Binding.Descriptor.Sources.Any(child =>
                    StringComparer.Ordinal.Equals(child.OwnerPath, owner.Path)
                    && child.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence))
            {
                _restricted.Add(owner);
            }
        }
    }

    /// <summary>Gets exact SQL-root receipts produced by this live published temporal owner.</summary>
    internal IReadOnlySet<Expression> KnownRoots => _tables.KnownRoots;

    public ValueTask DisposeAsync() => _tables.DisposeAsync();

    internal static async ValueTask<MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        var admission = new MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);
        GraphRelationalAvailabilityPreparation<TNodeKey>? prepare = null;

        try
        {
            if (source.Identity.Nodes.Any(admission._restricted.Contains))
            {
                admission._nodes = await admission
                    ._tables
                    .CreateLookupAsync(
                        [Columns(admission._nodeKey, "K")],
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (admission._needsEdges
                && source.EdgeSources.Any(admission._restricted.Contains))
            {
                admission._edges = await admission
                    ._tables
                    .CreateLookupAsync(
                        [admission.EdgeColumns()],
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var features = source.Features(session.Execution, cancellationToken);
            prepare = new GraphRelationalAvailabilityPreparation<TNodeKey>(
                request.Binding.Descriptor,
                features,
                session.Execution);

            var owners = admission._needsEdges
                ? source.Identity.Nodes.Concat(source.EdgeSources)
                : source.Identity.Nodes;

            foreach (var owner in owners.Where(admission._restricted.Contains))
            {
                var roles = GraphRelationalAvailabilityPreparation<TNodeKey>.Roles(owner);
                using var cursor = features.Open(owner, roles);

                while (true)
                {
                    using var page = await cursor
                        .ReadAsync(128, cancellationToken)
                        .ConfigureAwait(false);

                    if (page is null)
                    {
                        break;
                    }

                    using var availability = await prepare
                        .PrepareAsync(page, roles, cancellationToken)
                        .ConfigureAwait(false);

                    using var accepted = new RetainedRows(session.Execution, page.Count);

                    for (var index = 0; index < page.Count; index++)
                    {
                        if (await ContainsAsync(
                                availability[index],
                                request.AsOfUtc!.Value,
                                session.Execution,
                                cancellationToken)
                            .ConfigureAwait(false))
                        {
                            var row = page.Rows[index];

                            if (owner.Kind is not GraphSourceKind.Edge)
                            {
                                accepted.Rows.Add(MySqlGraphProjection.Split(admission._nodeKey, row.Key!));
                            }
                            else if (admission._edgeKey is { } edgeKey)
                            {
                                accepted.Rows.Add(MySqlGraphProjection.Split(edgeKey, row.Key!));
                            }
                            else if (row.EdgeFacts is { SourceExists: true, TargetExists: true } facts)
                            {
                                accepted.Rows.Add(
                                    MySqlGraphProjection
                                        .Split(admission._nodeKey, facts.Source)
                                        .Concat(MySqlGraphProjection.Split(admission._nodeKey, facts.Target))
                                        .Append(facts.Kind)

                                        // WHY: Keep this eager materialization explicit instead of using a spread.
                                        // ReSharper disable once UseCollectionExpression
                                        .ToArray());
                            }
                        }
                    }

                    var edge = owner.Kind is GraphSourceKind.Edge;
                    var columns = edge
                        ? admission.EdgeColumns()
                        : Columns(admission._nodeKey, "K");

                    await admission
                        ._tables
                        .AppendAsync(
                            edge
                                ? admission._edges
                                : admission._nodes
                                ?? throw new InvalidOperationException("Restricted nodes have no admission table."),
                            columns,
                            accepted.Rows,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var completedPreparation = prepare;
            prepare = null;
            completedPreparation.Dispose();
            admission._tables.Publish();

            return admission;
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Capture(prepare, primary);
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(admission, failure)
                    .ConfigureAwait(false));

            throw;
        }
    }

    internal Expression Predicate(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (!_restricted.Contains(source))
        {
            return Expression.Constant(true);
        }

        var edge = source.Kind is GraphSourceKind.Edge;
        var root = _tables.Root(
            edge
                ? _edges
                : _nodes
                ?? throw new InvalidOperationException("Restricted nodes have no admission table."));

        var admitted = Expression.Parameter(root.ElementType, "temporallyAdmitted");
        Expression predicate;

        if (!edge)
        {
            predicate = EqualKey(source.Key!, row, _nodeKey, admitted, "K");
        }
        else if (_edgeKey is { } edgeKey)
        {
            predicate = EqualKey(source.Key!, row, edgeKey, admitted, "E");
        }
        else
        {
            var from = _source.Identity.Endpoint(source.SourceKey!, row)
                .Key;

            var to = _source.Identity.Endpoint(source.TargetKey!, row)
                .Key;

            var kind = MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
            var forward = Expression.AndAlso(EqualValue(from, admitted, "S"), EqualValue(to, admitted, "T"));
            var reverse = Expression.AndAlso(EqualValue(from, admitted, "T"), EqualValue(to, admitted, "S"));
            predicate = Expression.AndAlso(
                MySqlGraphProjection.Equal(kind, Field(admitted, "Kind")),
                Expression.OrElse(
                    forward,
                    Expression.AndAlso(
                        Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected)),
                        reverse)));
        }

        return MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, admitted));
    }

    /// <summary>Reads both endpoint flags from one physical admission relation in the native statement.</summary>
    internal Expression EndpointMask(
        GraphSourceDescriptor edge,
        Expression row,
        Expression from,
        Expression to
    )
    {
        Expression selected = Expression.Constant(0);

        if (_nodes is not null)
        {
            var root = _tables.Root(_nodes);
            var admitted = Expression.Parameter(root.ElementType, "pairAdmission");
            selected = MySqlGraphTemporalAdmissionQuery.PairMask(
                root,
                admitted,
                EqualValue(from, admitted, "K"),
                EqualValue(to, admitted, "K"));
        }

        var restrictedFrom = Business(edge.SourceKey!, true);
        var restrictedTo = Business(edge.TargetKey!, true);
        var unrestrictedFrom = Business(edge.SourceKey!, false);
        var unrestrictedTo = Business(edge.TargetKey!, false);

        // WHY: An unrestricted alias must satisfy its own ordinary conditions; another alias cannot lend them.
        return MySqlGraphTemporalAdmissionQuery.Combine(
            selected,
            restrictedFrom,
            restrictedTo,
            unrestrictedFrom,
            unrestrictedTo);

        Expression Business(
            GraphKeyDescriptor endpoint,
            bool restricted
        ) => _source.Identity.Endpoint(
                endpoint,
                row,
                false,
                source => _restricted.Contains(source) == restricted)
            .Admitted;
    }

    private Expression EqualKey(
        GraphKeyDescriptor original,
        Expression row,
        GraphKeyDescriptor canonical,
        Expression admitted,
        string prefix
    )
    {
        Expression equal = Expression.Constant(true);

        for (var index = 0; index < canonical.Components.Count; index++)
        {
            var component = GraphRelationalCanonicalIdentity.Component(original, canonical.Components[index].Path);
            equal = Expression.AndAlso(
                equal,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Component(component, row),
                    Field(
                        admitted,
                        prefix
                        + index
                            .ToString(CultureInfo.InvariantCulture))));
        }

        return equal;
    }

    private Expression EqualValue(
        Expression value,
        Expression admitted,
        string prefix
    )
    {
        Expression equal = Expression.Constant(true);

        for (var index = 0; index < _nodeKey.Components.Count; index++)
        {
            equal = Expression.AndAlso(
                equal,
                MySqlGraphProjection.Equal(
                    GraphKeyExpressionShape.ReadComponent(value, _nodeKey.Components[index].Path),
                    Field(admitted, prefix + index.ToString(CultureInfo.InvariantCulture))));
        }

        return equal;
    }

    private Expression Field(
        Expression row,
        string name
    ) => MySqlGraphProjection.Property(row, _tables.Metadata.FindProperty(name)!);

    private static string[] Columns(
        GraphKeyDescriptor key,
        string prefix
    ) => key
        .Components
        .Select((_, index) =>
            prefix + index.ToString(CultureInfo.InvariantCulture))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private string[] EdgeColumns() => _edgeKey is { } key
        ? Columns(key, "E")
        : Columns(_nodeKey, "S")
            .Concat(Columns(_nodeKey, "T"))
            .Append("Kind")

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

    private static async ValueTask<bool> ContainsAsync(
        IGraphJourneyAvailabilitySource source,
        DateTime instant,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var demand = GraphTickRange.Point(instant);
        execution.Retain(1, GraphRetainedRole.TemporalContinuation);
        IGraphJourneyAvailabilityCursor? cursor = null;
        Exception? failure = null;
        var found = false;

        try
        {
            cursor = await source
                .OpenAsync(demand, execution, cancellationToken)
                .ConfigureAwait(false);

            GraphJourneyTemporalCoverage? previous = null;

            while (true)
            {
                using var batch = await cursor
                    .ReadAsync(1, cancellationToken)
                    .ConfigureAwait(false);

                cursor.Coverage.ValidateProgress(demand, previous, batch is null);
                previous = cursor.Coverage;

                if (batch is null)
                {
                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    found |= batch[index]
                        .Contains(instant.Ticks);
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.TemporalContinuation);
        GraphReadCleanup.Throw(failure);

        return found;
    }

    private sealed class RetainedRows : IDisposable
    {
        private readonly int _capacity;
        private readonly GraphExecutionScope _execution;

        internal RetainedRows(
            GraphExecutionScope execution,
            int capacity
        )
        {
            _execution = execution;
            _capacity = capacity;
            execution.Retain(capacity);
            Rows = new List<object?[]>(capacity);
        }

        internal List<object?[]> Rows { get; }

        public void Dispose()
        {
            Rows.Clear();
            _execution.Release(_capacity);
        }
    }
}
