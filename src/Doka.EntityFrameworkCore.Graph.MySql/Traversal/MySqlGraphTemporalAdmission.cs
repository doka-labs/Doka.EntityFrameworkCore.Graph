namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stores exact temporal admission as native identities under the existing operation owner.</summary>
internal sealed partial class MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphKeyDescriptor? _edgeKey;
    private readonly Dictionary<GraphSourceDescriptor, GraphRelationalIntervalPredicate> _intervals = [];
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

    /// <summary>Gets whether native endpoint pairing must avoid reopening a node work table.</summary>
    internal bool UsesNodeTable => _nodes is not null;

    public ValueTask DisposeAsync() => _tables.DisposeAsync();

    /// <summary>Returns the only temporal restriction if the complete owner scan validated it.</summary>
    internal GraphRelationalIntervalPredicate? SingleEdgeInterval(
        GraphSourceDescriptor edge
    ) => _restricted.Count == 0 && _intervals.Count == 1
        ? _intervals.GetValueOrDefault(edge)
        : null;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            var features = source.Features(session.Execution, cancellationToken);
            var owners = admission._needsEdges
                ? source.Identity.Nodes.Concat(source.EdgeSources)
                : source.Identity.Nodes;

            // WHY: The owners concatenate the two stored source lists, which stay unchanged; validation reads
            // them first and preparation reads them again for the owners that remain restricted.
            // ReSharper disable once PossibleMultipleEnumeration
            foreach (var owner in owners)
            {
                // WHY: Validate every present interval before inlining. A failed proof must replay the
                // original projection to report its precise domain error, even for an unreachable owner.
                var singleSource = owner.Kind is GraphSourceKind.Edge
                    ? source.EdgeSources.Count == 1
                    : source.Identity.Nodes.Count == 1;

                if (singleSource
                    && admission._restricted.Contains(owner)
                    && GraphRelationalIntervalPredicate.TryCreate(
                        request.Binding.Descriptor,
                        owner,
                        request.AsOfUtc!.Value) is { } interval
                    && await features
                        .IsValidAsync(owner, interval, cancellationToken)
                        .ConfigureAwait(false))
                {
                    admission._intervals.Add(owner, interval);
                    admission._restricted.Remove(owner);
                }
            }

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

            prepare = new GraphRelationalAvailabilityPreparation<TNodeKey>(
                request.Binding.Descriptor,
                features,
                session.Execution);

            // WHY: The owners concatenate the two unchanged stored source lists; see the validation pass above.
            // ReSharper disable once PossibleMultipleEnumeration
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
                            admission.Accept(accepted.Rows, owner, page, index);
                        }
                    }

                    var (table, columns) = admission.AdmissionTable(owner);
                    await admission
                        ._tables
                        .AppendAsync(table, columns, accepted.Rows, cancellationToken)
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

    // WHY: Key components carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    /// <summary>Adds the admitted owner's node key, edge key or complete endpoint tuple.</summary>
    private void Accept(
        List<object?[]> accepted,
        GraphSourceDescriptor owner,
        MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Page page,
        int index
    )
    {
        var row = page.Rows[index];

        if (owner.Kind is not GraphSourceKind.Edge)
        {
            accepted.Add(MySqlGraphProjection.Split(_nodeKey, row.Key!));
        }
        else if (_edgeKey is { } edgeKey)
        {
            accepted.Add(MySqlGraphProjection.Split(edgeKey, row.Key!));
        }
        else if (row.EdgeFacts is { SourceExists: true, TargetExists: true } facts)
        {
            accepted.Add(
                MySqlGraphProjection
                    .Split(_nodeKey, facts.Source)
                    .Concat(MySqlGraphProjection.Split(_nodeKey, facts.Target))
                    .Append(facts.Kind)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }
    }

    private (string Table, string[] Columns) AdmissionTable(
        GraphSourceDescriptor owner
    )
    {
        var edge = owner.Kind is GraphSourceKind.Edge;
        var columns = edge
            ? EdgeColumns()
            : Columns(_nodeKey, "K");

        var table = edge
            ? _edges
            : _nodes
            ?? throw new InvalidOperationException("Restricted nodes have no admission table.");

        return (table, columns);
    }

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
